using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.Loader;
using Aix.Core;

namespace Aix.Service;

// 为新旧类型生成迁移计划，把旧对象中的状态迁移到新对象。
// 说明：按新版标有 Stateful 的可写成员名查找旧值，不按 Id 匹配。
// 说明：成员类型不同时，仅当两者都是由可回收的加载上下文加载的类时，才尝试递归迁移。
// 注意：同类型的引用会直接复用。修改可变对象会影响旧版，保留旧版私有对象也会阻止卸载。
internal sealed class Transfer
{
    // 保存本次生成计划时已处理的类型对，供多个成员复用。
    // 注意：复制委托会引用新旧类型，长期缓存会阻止程序集卸载。
    private readonly Dictionary<(Type, Type), Plan> _plans = new();
    // 记录当前递归路径上的类型对，用于发现循环依赖。
    private readonly HashSet<(Type, Type)> _building = new();

    // 为一对新旧类型生成迁移计划，列出可复制的成员和无法迁移的原因。
    public static Plan GetPlan(Type oldType, Type newType) => new Transfer().GetPlanInternal(oldType, newType, "");

    // 为当前成员取得或创建迁移计划，遇到类型循环时报告所在路径。
    private Plan GetPlanInternal(Type oldType, Type newType, string path)
    {
        if (_plans.TryGetValue((oldType, newType), out var cached)) return cached;

        // 即使成员当前为 null，类型上的循环也会使计划无限递归。
        if (!_building.Add((oldType, newType)))
            throw new InvalidOperationException(
                $"Cycle in state transfer at {path}: {oldType.FullName} <-> {newType.FullName}");

        try
        {
            var plan = Build(oldType, newType, path);
            _plans.Add((oldType, newType), plan);
            return plan;
        }
        finally
        {
            _building.Remove((oldType, newType));
        }
    }

    // 检查新类型能否实例化，并按成员匹配结果生成复制委托。
    // 注意：新类型必须是具有公共无参构造函数的具体类。任一层丢失已标记的旧状态或遇到不兼容的类型，整个计划都无法执行。
    private Plan Build(Type oldType, Type newType, string path)
    {
        var target = path.Length == 0 ? newType.FullName : $"{path}: {newType.FullName}";
        if (!newType.IsClass || newType.IsAbstract)
            throw new InvalidOperationException($"State transfer requires a concrete class: {target}");
        if (newType.GetConstructor(Type.EmptyTypes) is null)
            throw new InvalidOperationException($"State transfer requires a public parameterless constructor: {target}");

        var oldMembers = ReadableMembers(oldType);
        var newMembers = WritableMembers(newType);

        var copied = new List<string>();
        var dropped = new List<string>();
        var defaulted = new List<string>();
        var incompatible = new List<string>();
        var bindings = new List<MemberBinding>();

        var src = Expression.Parameter(typeof(object), "old");
        var srcTyped = Expression.Convert(src, oldType);

        foreach (var (name, newMember) in newMembers)
        {
            if (!oldMembers.TryGetValue(name, out var oldMember))
            {
                defaulted.Add(name);
                continue;
            }

            var oldMemberType = MemberType(oldMember);
            var newMemberType = MemberType(newMember);

            if (oldMemberType == newMemberType)
            {
                // 声明类型相同的引用成员会共享对象，不会创建副本。
                bindings.Add(Expression.Bind(newMember,
                    Expression.MakeMemberAccess(srcTyped, oldMember)));
                copied.Add(name);
            }
            else if (oldMemberType.IsClass && newMemberType.IsClass
                                           && IsHot(oldMemberType) && IsHot(newMemberType))
            {
                // 复用的是类型的迁移计划，不是迁移后的对象。不同成员需要分别记录错误路径。
                var sub = GetPlanInternal(oldMemberType, newMemberType, path.Length == 0 ? name : $"{path}.{name}");
                foreach (var member in sub.Defaulted) defaulted.Add($"{name}.{member}");
                if (!sub.CanCopy)
                {
                    foreach (var member in sub.Dropped) dropped.Add($"{name}.{member}");
                    foreach (var reason in sub.Incompatible) incompatible.Add($"{name}.{reason}");
                    continue;
                }

                // 子计划已处理 null。提前判空会让同一个属性读取两次。
                var call = Expression.Invoke(Expression.Constant(sub.Copy), Expression.MakeMemberAccess(srcTyped, oldMember));
                bindings.Add(Expression.Bind(newMember, Expression.Convert(call, newMemberType)));
                copied.Add(name);
            }
            else
            {
                // List<T> 的元素类型来自不同版本时，列表类型也不同。默认迁移不会逐个转换元素。
                incompatible.Add($"{name}: {oldMemberType.Name} -> {newMemberType.Name}");
            }
        }

        // 旧版本明确标记的状态不能悄悄丢失，即使新版本只是漏写了标记。
        foreach (var (name, oldMember) in oldMembers)
            if (!newMembers.ContainsKey(name) && oldMember.GetCustomAttribute<StatefulAttribute>() is not null)
                dropped.Add(name);

        // 不能让调用方在部分状态丢失时仍得到一个看似可用的新对象。
        if (dropped.Count != 0 || incompatible.Count != 0)
            return new Plan(null, copied, dropped, defaulted, incompatible);

        // 同一份计划可能迁移很多对象。先编译成委托，避免对每个成员反复调用反射。
        // 说明：2026-10-22 在 .NET 10 上对 100 万个同型对象（每个 30 个成员）测了 5 轮。
        // 服务器垃圾回收模式下，编译委托和反射赋值的耗时中位数分别为 66 和 590 毫秒，不含完整换版流程。
        var body = Expression.MemberInit(Expression.New(newType), bindings);
        var copy = Expression.Lambda<Func<object, object>>(
            Expression.Condition(
                Expression.Equal(src, Expression.Constant(null, typeof(object))),
                Expression.Constant(null, typeof(object)),
                Expression.Convert(body, typeof(object))),
            src).Compile();

        return new Plan(copy, copied, dropped, defaulted, incompatible);
    }

    // 取得字段或属性声明的类型。
    private static Type MemberType(MemberInfo member)
    {
        return member is FieldInfo f ? f.FieldType : ((PropertyInfo)member).PropertyType;
    }

    // 按名称收集旧对象可读的实例字段和非索引属性，不要求标有 Stateful。
    // 说明：逐层查找才能包含基类的私有成员。同名时优先使用派生类的成员。
    // 说明：跳过以 < 开头的编译器生成字段，避免把自动属性的值重复计算。
    private static Dictionary<string, MemberInfo> ReadableMembers(Type type)
    {
        var result = new Dictionary<string, MemberInfo>();
        var declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        for (var t = type; t is not null; t = t.BaseType)
        {
            foreach (var f in t.GetFields(declared))
                if (!f.Name.StartsWith('<'))
                    result.TryAdd(f.Name, f);
            foreach (var p in t.GetProperties(declared))
                if (p.GetGetMethod(true) != null && p.GetIndexParameters().Length == 0)
                    result.TryAdd(p.Name, p);
        }

        return result;
    }

    // 收集新对象中标有 Stateful 的可写实例字段和非索引属性。
    // 说明：包含基类私有成员，不包含只读字段、无写入方法的属性及自动属性的后备字段。
    private static Dictionary<string, MemberInfo> WritableMembers(Type type)
    {
        var result = new Dictionary<string, MemberInfo>();
        var declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        for (var t = type; t is not null; t = t.BaseType)
        {
            foreach (var f in t.GetFields(declared))
                if (!f.IsInitOnly && !f.Name.StartsWith('<') && f.GetCustomAttribute<StatefulAttribute>() is not null)
                    result.TryAdd(f.Name, f);
            foreach (var p in t.GetProperties(declared))
                if (p.GetCustomAttribute<StatefulAttribute>() is not null
                    && p.GetSetMethod(true) != null && p.GetIndexParameters().Length == 0)
                    result.TryAdd(p.Name, p);
        }

        return result;
    }

    // 判断类型所在的程序集是否由可回收的加载上下文加载。
    internal static bool IsHot(Type type)
    {
        return AssemblyLoadContext.GetLoadContext(type.Assembly) is { IsCollectible: true };
    }

    // 描述一对新旧类型的状态匹配结果，并在兼容时提供复制操作。
    public sealed class Plan
    {
        // 保存已编译的复制操作，无法完整迁移时为 null。
        private readonly Func<object, object>? _copy;

        // 汇总复制操作及各类成员的匹配结果。
        internal Plan(Func<object, object>? copy,
            List<string> copied, List<string> dropped,
            List<string> defaulted, List<string> incompatible)
        {
            _copy = copy;
            Copied = copied;
            Dropped = dropped;
            Defaulted = defaulted;
            Incompatible = incompatible;
        }

        // 取得从旧对象创建新对象的复制委托，输入为 null 时结果也为 null。
        // 注意：计划无法执行时，读取此属性会抛出包含成员匹配结果的异常。
        public Func<object, object> Copy => _copy ?? throw new InvalidOperationException($"Cannot migrate service state: {this}");
        // 表示计划能否复制所有需要保留的状态。
        // 注意：即使计划可用，实际复制时构造函数或属性访问仍可能抛出异常。
        public bool CanCopy => _copy is not null;

        // 可以直接赋值或递归复制的成员名，不表示已经执行了复制。
        public IReadOnlyList<string> Copied { get; }

        // 旧对象中已标记、但在新对象中被删除、取消标记或无法写入的成员路径。
        public IReadOnlyList<string> Dropped { get; }

        // 新对象中找不到旧值的成员路径，复制时保留其初始值。
        public IReadOnlyList<string> Defaulted { get; }

        // 同名成员无法转换的路径及新旧声明类型。
        public IReadOnlyList<string> Incompatible { get; }

        // 列出各类成员的匹配结果，便于定位阻止迁移的状态。
        public override string ToString()
        {
            return $"copied=[{string.Join(",", Copied)}] dropped=[{string.Join(",", Dropped)}]"
                   + $" defaulted=[{string.Join(",", Defaulted)}] incompatible=[{string.Join(",", Incompatible)}]";
        }
    }
}
