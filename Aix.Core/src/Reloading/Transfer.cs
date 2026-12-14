using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.Loader;
using Aix.Core.Service;

namespace Aix.Core.Reloading;

// 热更换手时的状态迁移:旧实例的值逐成员直接迁进新实例,不经过字节。
// 换手时刻新旧两个世界同时活着,这是它成立的前提(崩溃重启没有这个前提,见 docs/structure.md)。
//
// 按 (旧类型, 新类型) 生成一份迁移计划,用表达式树编译成委托后缓存复用:
// 反射只在计划生成时用一次,逐对象的迁移循环里只调用委托。
//
// 名词说明——热类型/冷类型,按"类型定义所在的程序集住在哪一侧"分:
//   热类型:定义在热更模块里的类型。模块程序集装载在可回收的 AssemblyLoadContext,
//          换版时旧副本整只卸载、装新副本,业务 service 类和模块内定义的数据类都是这种
//   冷类型:定义在框架/契约/entity 等常驻程序集里的类型。随进程启动装进默认 ALC,
//          整个进程只有一份,从不卸载
// (判定实现见下方 IsHot:看程序集是否挂在可回收 ALC 上)
//
// 成员配对规则(按名字,标注以新侧为准):
// - 新类型里标了 [StateField] 的成员,按名字到旧实例里找值——旧侧不看注解:
//   旧版本忘标的字段,新版本补上注解就能把数据迁过来(补救窗口永远在还没换版的新代码里)
// - 旧/新成员是同一个 Type:值直接迁。基元/枚举按值,字符串/List/冷类型按引用共享
// - 双方都是热 class(新旧程序集里的同名类型):递归迁移,对子类型再生成一份计划
// - 新侧标注、旧侧没有这个名字:新实例保持默认值(进 Defaulted)
// - 旧侧标了 [StateField] 但新侧没进面(成员删了、没标或写不进):值不迁(进 Dropped)——报出来,不静默
// - 同名但类型对不上(如 int -> string、冷热混):不迁(进 Incompatible)
//
// 新侧标注 = 可读写实例成员才进面:
// 想跨版本活下来的状态就标注——业务状态常写在私有字段、非 public 属性上
// (ServiceBase.Store 就是 protected internal)，可见性不该决定状态存亡。
// 没标注的不迁：包着原生库数据的成员(如 C++ 寻路库加载的网格、句柄)本来就不能按引用带进新版本，
// 不标注、换版后新实例自己重建；框架注入的成员(ActorContext/Logger)没标注，天然不迁，
// 换版流程在迁移后重新注入。ServiceBase.Store 标着 [StateField(Id=0)]，按冷类型引用共享迁——
// 状态仓库跨版本是同一个对象。注解上的 Id 是给序列化对位用的(消费方还没落地)，迁移不看它，按名字配对。
// 自动属性的背板字段(<X>k__BackingField)与编译器生成的字段不进面——属性本身已入面，
// 背板再迁一份就是同一个值写两遍。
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

    // 取 (旧类型, 新类型) 的迁移计划;第一次会反射比对成员并编译委托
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
                $"热更迁移遇到循环引用: {oldType.FullName} <-> {newType.FullName}");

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
                $"热更迁移的目标类型必须是具体 class: {newType.FullName}");
        if (newType.GetConstructor(Type.EmptyTypes) is null)
            throw new InvalidOperationException(
                $"热更迁移的目标类型需要公共无参构造: {newType.FullName}");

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
                // 同一个 Type:值直接迁,引用类型按引用共享
                bindings.Add(Expression.Bind(newMember,
                    Expression.MakeMemberAccess(srcTyped, oldMember)));
                copied.Add(name);
            }
            else if (oldMemberType.IsClass && newMemberType.IsClass
                     && IsHot(oldMemberType) && IsHot(newMemberType))
            {
                // 新旧程序集里的同名热类型:递归迁移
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

        // 旧侧标了 [StateField] 但新侧没进面(删了、没标或写不进):值不迁,报告出来不静默
        foreach (var (name, oldMember) in oldMembers)
            if (!newMembers.ContainsKey(name) && oldMember.GetCustomAttribute<StateFieldAttribute>() is not null)
                dropped.Add(name);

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

    // 旧侧候选:读得到的实例成员(字段总能读,属性要有 getter),不限可见性,不看注解——
    // 标注以新侧为准,旧版本忘标的成员照样能被新版本的注解捞回来。
    // 反射的 NonPublic 只回"本人声明"的 private 成员、不回基类的(CLR 语义),必须逐层 BaseType
    // 用 DeclaredOnly 收齐——业务基类(RoomBase 之类)的私有状态也要在候选里,否则静默丢;
    // 同名成员派生侧赢(TryAdd,循环从最派生类型往基类走)。'<' 开头的是编译器生成的
    // 字段(自动属性背板等),属性本身已入候选,不收
    private static Dictionary<string, MemberInfo> ReadableMembers(Type type)
    {
        var result = new Dictionary<string, MemberInfo>();
        var declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        for (var t = type; t is not null; t = t.BaseType)
        {
            foreach (var f in t.GetFields(declared))
                if (!f.Name.StartsWith('<')) result.TryAdd(f.Name, f);
            foreach (var p in t.GetProperties(declared))
                if (p.GetGetMethod(true) != null && p.GetIndexParameters().Length == 0)
                    result.TryAdd(p.Name, p);
        }

        return result;
    }

    // 新侧迁移面:标了 [StateField] 且写得进去的实例成员(非 readonly 字段,或带 setter 的属性),不限可见性;
    // 同样逐层收基类的 private 声明
    private static Dictionary<string, MemberInfo> WritableMembers(Type type)
    {
        var result = new Dictionary<string, MemberInfo>();
        var declared = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        for (var t = type; t is not null; t = t.BaseType)
        {
            foreach (var f in t.GetFields(declared))
                if (!f.IsInitOnly && !f.Name.StartsWith('<') && f.GetCustomAttribute<StateFieldAttribute>() is not null)
                    result.TryAdd(f.Name, f);
            foreach (var p in t.GetProperties(declared))
                if (p.GetCustomAttribute<StateFieldAttribute>() is not null
                    && p.GetSetMethod(true) != null && p.GetIndexParameters().Length == 0)
                    result.TryAdd(p.Name, p);
        }

        return result;
    }

    // 类型是否来自可回收 ALC(即热程序集)。
    // 服务是否参与热更也只看它: 类在热程序集里才会换版(见 Reference.Reloadable)
    internal static bool IsHot(Type type)
    {
        return AssemblyLoadContext.GetLoadContext(type.Assembly) is { IsCollectible: true };
    }

    // 一对 (旧类型, 新类型) 的迁移计划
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

        // 迁移委托:传旧实例,返回按新类型无参构造再逐成员赋值的新实例;传 null 返回 null
        public Func<object, object> Copy { get; }

        // 迁过去的成员名(含直迁和递归迁移)
        public IReadOnlyList<string> Copied { get; }

        // 旧侧标了 [StateField] 但新侧没进面(删了、没标或写不进),值被丢弃
        public IReadOnlyList<string> Dropped { get; }

        // 新有旧无,新实例保持默认值
        public IReadOnlyList<string> Defaulted { get; }

        // 同名但类型对不上,没迁
        public IReadOnlyList<string> Incompatible { get; }

        public override string ToString()
        {
            return $"copied=[{string.Join(",", Copied)}] dropped=[{string.Join(",", Dropped)}]"
                 + $" defaulted=[{string.Join(",", Defaulted)}] incompatible=[{string.Join(",", Incompatible)}]";
        }
    }
}
