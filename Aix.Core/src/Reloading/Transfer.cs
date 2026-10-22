using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.Loader;

namespace Aix.Core.Reloading;

// 热更换手时的状态搬运:旧实例的值逐成员直接搬进新实例,不经过字节。
// 换手时刻新旧两个世界同时活着,这是它成立的前提(崩溃重启没有这个前提,见 docs/structure.md)。
//
// 按 (旧类型, 新类型) 生成一份搬运计划,用表达式树编译成委托后缓存复用:
// 反射只在计划生成时用一次,逐对象的搬运循环里只调用委托。
//
// 名词说明——热类型/冷类型,按"类型定义所在的程序集住在哪一侧"分:
//   热类型:定义在热更模块里的类型。模块程序集装载在可回收的 AssemblyLoadContext,
//          换版时旧副本整只卸载、装新副本,业务 service 类和模块内定义的数据类都是这种
//   冷类型:定义在框架/契约/entity 等常驻程序集里的类型。随进程启动装进默认 ALC,
//          整个进程只有一份,从不卸载
// (判定实现见下方 IsHot:看程序集是否挂在可回收 ALC 上)
//
// 成员配对规则(按名字):
// - 旧/新成员是同一个 Type:值直接搬。基元/枚举按值,字符串/List/冷类型按引用共享
// - 双方都是热 class(新旧程序集里的同名类型):递归搬运,对子类型再生成一份计划
// - 旧有新无:值被丢弃(进 Dropped)
// - 新有旧无:新实例保持默认值(进 Defaulted)
// - 同名但类型对不上(如 int -> string、冷热混):不搬(进 Incompatible)
//
// 搬运面 = public 实例字段(非 readonly)+ 有 public getter/setter 的属性。
// 不想被搬运的成员(派生缓存等)写成只读属性或 readonly 字段,天然跳过;
// ServiceBase 的注入成员(internal set)也不在搬运面,由换版流程重新注入。
//
// 限制:
// - 热元素集合(如 List<热Item>)不递归,整成员按 Incompatible 处理
// - 字段声明为冷类型、运行时装的却是热实例(如 object/接口/冷基类声明的字段,
//   引用了热模块里某个类的对象):按声明类型走"同一个 Type 直搬",引用共享
//   会钉住旧 ALC(状态纪律本来就禁止这种字段)
// - 按声明类型处理,不按运行时类型分派
// - 热类型循环引用(热A字段引用热B、热B又引用热A)抛异常
//
// 性能参考(2026-10-22 实测,临时基准工程,.NET 10,20 核开发机,
// 100 万对象 × 30 成员[12 值类型/字符串/List 混合],5 轮取中位,数字为 "服务器GC/工作站GC"):
//
//   编译委托直搬(本模块的路径)          66 / 192 ms,分配 244MB
//   反射直搬(PropertyInfo.SetValue)    590 / 705 ms,分配 771MB(值类型读写各装箱一次)
//   仅 new 空壳(下限对照)              27 / 130 ms
//   MemoryPack VT 序列化                 297 / 294 ms
//   MemoryPack VT 反序列化               537 / ~1300 ms(工作站 GC 下整图存活,抖动大)
//
//   10 线程各搬 10 万(同时压 = 最坏上界,真实换版逐 actor 排队只会更松):
//   编译直搬 29 / 226 ms;仅造壳 13 / 221 ms
//
// 结论:
//   - 缓存里必须存编译好的委托。退化成存 PropertyInfo[] 字段表逐对象反射,
//     就是上面 590ms 那一行,比 VT 序列化单项还慢;编译版 66ms 对字节往返
//     834ms(297+537)约 12 倍
//   - 分配 244MB 与"仅造壳"一行相同量级 = 拷贝本身零额外分配,引用成员全部共享
//   - 工作站 GC 下多线程互相拖累(10 线程 226ms 反而比单线程 192ms 慢),
//     服务器 GC 同场景 29ms —— 进程要开 ServerGarbageCollection
//   - 反射的坑:自动属性类上 GetFields(Public | Instance) 返回空数组
//     (背板字段是私有的),拿它写拷贝会静默变成只造壳不搬值
//
// 注:基准是同型"属性→属性"拷贝;真实换版是旧 getter → 新 setter 跨两个类型,
// 技巧与成本量级同形。
public static class Transfer
{
    [Reloadaware(Tips = "编译出的委托引用着新旧类型的成员,不清掉就钉着旧 ALC;换版收尾必须按旧程序集 Forget")]
    private static readonly ConcurrentDictionary<(Type Old, Type New), Plan> Cache = new();

    // 取 (旧类型, 新类型) 的搬运计划;第一次会反射比对成员并编译委托
    public static Plan GetPlan(Type oldType, Type newType)
    {
        return GetPlanInternal(oldType, newType, new HashSet<(Type, Type)>());
    }

    // 换版收尾必须调用:清掉所有碰到该程序集类型的计划(嵌套热类型的子计划一并清掉)。
    // 对每个要卸载的旧程序集调用一次即可
    public static void Forget(Assembly assembly)
    {
        foreach (var key in Cache.Keys)
        {
            if (key.Old.Assembly == assembly || key.New.Assembly == assembly)
                Cache.TryRemove(key, out _);
        }
    }

    private static Plan GetPlanInternal(Type oldType, Type newType, HashSet<(Type, Type)> building)
    {
        if (Cache.TryGetValue((oldType, newType), out var cached)) return cached;

        // 同一对类型递归回来 = 循环引用
        if (!building.Add((oldType, newType)))
            throw new InvalidOperationException(
                $"热更搬运遇到循环引用: {oldType.FullName} <-> {newType.FullName}");

        try
        {
            var plan = Build(oldType, newType, building);
            Cache[(oldType, newType)] = plan;
            return plan;
        }
        finally
        {
            building.Remove((oldType, newType));
        }
    }

    private static Plan Build(Type oldType, Type newType, HashSet<(Type, Type)> building)
    {
        if (!newType.IsClass || newType.IsAbstract)
            throw new InvalidOperationException(
                $"热更搬运的目标类型必须是具体 class: {newType.FullName}");
        if (newType.GetConstructor(Type.EmptyTypes) is null)
            throw new InvalidOperationException(
                $"热更搬运的目标类型需要公共无参构造: {newType.FullName}");

        var oldMembers = ReadableMembers(oldType);
        var newMembers = WritableMembers(newType);

        var copied = new List<string>();
        var dropped = new List<string>();
        var defaulted = new List<string>();
        var incompatible = new List<string>();
        var bindings = new List<MemberBinding>();

        var src = Expression.Parameter(typeof(object), "old");
        var srcTyped = Expression.Convert(src, oldType);

        foreach (var (name, oldMember) in oldMembers)
        {
            if (!newMembers.TryGetValue(name, out var newMember))
            {
                dropped.Add(name);
                continue;
            }

            var oldMemberType = MemberType(oldMember);
            var newMemberType = MemberType(newMember);

            if (oldMemberType == newMemberType)
            {
                // 同一个 Type:值直接搬,引用类型按引用共享
                bindings.Add(Expression.Bind(newMember,
                    Expression.MakeMemberAccess(srcTyped, oldMember)));
                copied.Add(name);
            }
            else if (oldMemberType.IsClass && newMemberType.IsClass
                     && IsHot(oldMemberType) && IsHot(newMemberType))
            {
                // 新旧程序集里的同名热类型:递归搬运
                var sub = GetPlanInternal(oldMemberType, newMemberType, building);
                var getOld = Expression.Convert(
                    Expression.MakeMemberAccess(srcTyped, oldMember), typeof(object));
                var call = Expression.Call(
                    Expression.Constant(sub.Copy),
                    typeof(Func<object, object>).GetMethod("Invoke")!,
                    getOld);
                // 值为 null 时保持 null,不能把 null 传进递归委托
                var guarded = Expression.Condition(
                    Expression.Equal(getOld, Expression.Constant(null, typeof(object))),
                    Expression.Constant(null, newMemberType),
                    Expression.Convert(call, newMemberType));
                bindings.Add(Expression.Bind(newMember, guarded));
                copied.Add(name);
            }
            else
            {
                incompatible.Add($"{name}: {oldMemberType.Name} -> {newMemberType.Name}");
            }
        }

        foreach (var (name, _) in newMembers)
        {
            if (!oldMembers.ContainsKey(name)) defaulted.Add(name);
        }

        var body = Expression.MemberInit(Expression.New(newType), bindings);
        var copy = Expression.Lambda<Func<object, object>>(
            Expression.Condition(
                Expression.Equal(src, Expression.Constant(null, typeof(object))),
                Expression.Constant(null, typeof(object)),
                Expression.Convert(body, typeof(object))),
            src).Compile();

        return new Plan(copy, copied, dropped, defaulted, incompatible);
    }

    private static Type MemberType(MemberInfo member)
    {
        return member is FieldInfo f ? f.FieldType : ((PropertyInfo)member).PropertyType;
    }

    // 旧侧搬运面:读得到的 public 成员(字段总能读,属性要有 public getter)
    private static Dictionary<string, MemberInfo> ReadableMembers(Type type)
    {
        var result = new Dictionary<string, MemberInfo>();
        foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
            result[f.Name] = f;
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (p.GetGetMethod(false) != null && p.GetIndexParameters().Length == 0)
                result[p.Name] = p;
        return result;
    }

    // 新侧搬运面:写得进去的 public 成员(非 readonly 字段,或带 public setter 的属性)
    private static Dictionary<string, MemberInfo> WritableMembers(Type type)
    {
        var result = new Dictionary<string, MemberInfo>();
        foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
            if (!f.IsInitOnly) result[f.Name] = f;
        foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            if (p.GetSetMethod(false) != null && p.GetIndexParameters().Length == 0)
                result[p.Name] = p;
        return result;
    }

    // 类型是否来自可回收 ALC(即热程序集)
    private static bool IsHot(Type type)
    {
        return AssemblyLoadContext.GetLoadContext(type.Assembly) is { IsCollectible: true };
    }

    // 一对 (旧类型, 新类型) 的搬运计划
    public sealed class Plan
    {
        internal Plan(Func<object, object> copy,
            List<string> copied, List<string> dropped,
            List<string> defaulted, List<string> incompatible)
        {
            Copy = copy;
            Copied = copied;
            Dropped = dropped;
            Defaulted = defaulted;
            Incompatible = incompatible;
        }

        // 搬运委托:传旧实例,返回按新类型无参构造再逐成员赋值的新实例;传 null 返回 null
        public Func<object, object> Copy { get; }

        // 搬过去的成员名(含直搬和递归搬运)
        public IReadOnlyList<string> Copied { get; }

        // 旧有新无,值被丢弃
        public IReadOnlyList<string> Dropped { get; }

        // 新有旧无,新实例保持默认值
        public IReadOnlyList<string> Defaulted { get; }

        // 同名但类型对不上,没搬
        public IReadOnlyList<string> Incompatible { get; }

        public override string ToString()
        {
            return $"copied=[{string.Join(",", Copied)}] dropped=[{string.Join(",", Dropped)}]"
                 + $" defaulted=[{string.Join(",", Defaulted)}] incompatible=[{string.Join(",", Incompatible)}]";
        }
    }
}
