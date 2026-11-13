using System.Diagnostics.CodeAnalysis;
using Aix.Conf;

namespace Aix.Core;

// server config facade
public static class Configure
{
    // 节点配置（conf/<node>.toml）装进这个空间
    private const string SpaceName = "main";
    private static Space MainSpace { get; set; } = null!;

    private static Space Space =>
        MainSpace ?? throw new Exception("node config not loaded yet");

    // 加载置文件到主空间
    // 同一个文件被加载多次会报错
    public static Space Load(string basedir, string conf)
    {
        var file = Path.Combine(basedir, conf);
        var variables = Variables.FromDictionary(
            new Dictionary<string, string>
            {
                ["basedir"] = basedir
            }
        );
        MainSpace = Config.Load(SpaceName, file, new LoadOptions { Variables = variables });
        return MainSpace;
    }


    // 根据 key 从配置中获取配置项
    // key: 可嵌套,如: datasource.main
    //      也可以是整个 section 名字,如: mesh
    public static T Get<T>(string key)
    {
        return Space.Get<T>(key);
    }

    // 获取完整的 Section 配置对象
    public static T Get<T>() where T : Section, new()
    {
        return Space.Get<T>();
    }

    // 根据 key 从配置中获取配置项
    // key: 可嵌套,如: datasource.main
    //      也可以是整个 section 名字,如: mesh
    public static bool TryGet<T>(string key, [MaybeNullWhen(false)] out T value)
    {
        return Space.TryGet(key, out value);
    }

    // 获取完整的 section 配置对象
    public static bool TryGet<T>([MaybeNullWhen(false)] out T value) where T : Section, new()
    {
        return Space.TryGet(out value);
    }

    // 只知道 section 类型，没办法使用泛型时使用
    public static bool TryGet(Type section, out object? value)
    {
        return Space.TryGet(section, out value);
    }

    // 按路径写一个配置项(缺的段自动创建)
    // 启动参数进配置走这里,如:把命令行的 --mode 写成 node.mode
    public static void Set(string key, object value)
    {
        Space.Set(key, value);
    }
}
