using System.Collections.Concurrent;
using System.Reflection;
using Aix.Conf;
using Aix.Core.Reloading;

namespace Aix.Core.Service;

[Reloadaware(Tips = "不能被 proto.Actor 底层持有")]
public readonly struct Meta
{
    private static readonly ConcurrentDictionary<string, Meta> Cache = new();

    #region Properties

    // 服务类型。
    public string Kind { get; init; }

    public bool Reloadable { get; init; }

    // service class type
    [Reloadaware(Tips = "会Keep住旧的ALC")] public Type Class { get; init; }

    // 服务的配置对象类型
    public Type? Conf { get; init; }

    // 服务实例数量。
    // 0: 不限，1: 单例，大于1: 多实例。
    public int Amount { get; init; }

    // 本服务依赖的服务类型。
    // 没有依赖时是空数组，不会是 null。
    public string[] Depends { get; init; }

    // 启动顺序权重的种子,来自 [Service(Weight)] 的声明(最小 1);算累计时被依赖方吃进去
    public long Weight { get; init; }

    #endregion

    private Meta(Type @class, ServiceAttribute attr)
    {
        Class = @class;
        Amount = attr.Amount;
        Kind = attr.Kind;
        Conf = attr.Conf;
        Depends = attr.Depends ?? [];
        Weight = attr.Weight;
        Reloadable = attr.Reloadable;
    }


    #region static methods

    public static Meta Resolve<T>(bool? save = false)
    {
        var m = Resolve(typeof(T));
        if (save == true) Add(m);
        return m;
    }

    private static void CheckAttr(Type type, ServiceAttribute? attr)
    {
        if (attr is null)
            throw new Exception(
                $"Type '{type.FullName}' is not a service: the [Service] attribute is missing.");

        if (string.IsNullOrWhiteSpace(attr.Kind))
            throw new Exception(
                $"'Kind' cannot be whitespace, service '{type.FullName}'");

        // kind 是字典键也是展示键(启动顺序表按空白对齐),内嵌空白没有正当用途,门口拦下
        if (attr.Kind.Any(char.IsWhiteSpace))
            throw new Exception(
                $"'Kind' cannot be whitespace, service '{type.FullName}'");

        if (attr.Amount < 0)
            throw new Exception($"'Amount' must > 0, service '{type.FullName}'");

        // 权重是启动顺序的唯一指标:种子 ≥ 1 才能保证被依赖方的累计严格大于依赖方,
        // 负数/零会排到依赖前面去,门口拦下
        if (attr.Weight < 1)
            throw new Exception(
                $"'Weight' must > 1, service '{type.FullName}'");

        // Conf should be Section type
        var cnf = attr.Conf;
        if (cnf is not null && !typeof(Section).IsAssignableFrom(cnf))
            throw new Exception(
                $"'Conf' must implement '{typeof(Section).FullName}', service '{type.FullName}'"
            );
    }

    // 获取指定 service 类型的元数据；
    public static Meta Resolve(Type type)
    {
        var attr = type.GetCustomAttribute<ServiceAttribute>(false);
        CheckAttr(type, attr);
        return new Meta(type, attr!);
    }

    // 系统启动时注册 meta，如果发现重复会抛出错误
    public static void Add(Meta meta)
    {
        if (Cache.TryAdd(meta.Kind, meta)) return;

        // 最常见的情况是两个模块用了同一个 kind, 报错带上两边的类名才好查
        Cache.TryGetValue(meta.Kind, out var existing);
        throw new Exception(
            $"Duplicate service kind: {meta.Kind}, declared by {existing.Class?.FullName} and {meta.Class?.FullName}");
    }

    // 热更时用新的 meta 替换旧的 meta
    // 以便能让旧的 ALC 不会因为 meta.Type 被框架层持有导致旧的 ALC 无法释放
    // 权重等声明值随新 [Service] 特性一起进来,不从旧 meta 继承
    public static void Replace(Meta meta)
    {
        // Replace = 严格换:没登记过的 kind 报错,不做静默插入
        if (!Cache.TryGetValue(meta.Kind, out _))
            throw new Exception($"cannot replace '{meta.Kind}': not registered");
        Cache[meta.Kind] = meta;
    }

    public static bool Get<T>(out Meta meta) where T : ServiceBase
    {
        var type = typeof(T);
        var attr = type.GetCustomAttribute<ServiceAttribute>(false);
        CheckAttr(type, attr);
        return Get(attr!.Kind, out meta);
    }

    // 根据类型获取 service meta
    public static bool Get(string kind, out Meta meta)
    {
        return Cache.TryGetValue(kind, out meta);
    }

    // return a readonly map
    public static IReadOnlyDictionary<string, Meta> Metas => Cache.AsReadOnly();

    #endregion


    #region instance methods

    public bool IsSingleton()
    {
        return Amount == Amounts.Singleton;
    }

    #endregion
}
