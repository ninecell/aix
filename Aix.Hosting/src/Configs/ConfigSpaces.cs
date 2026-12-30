using Aix.Conf;

namespace Aix.Hosting.Configs;

// 将节点配置和编排时指定的附加配置加载到同一个配置空间。
internal static class ConfigSpaces
{
    // 存放节点配置和附加配置的空间名称。
    public const string Main = "main";

    // 将指定文件合并到主配置空间，返回合并后的空间。
    // 说明：相对路径以节点基准目录为准，配置文件也可通过 basedir 变量引用该目录。
    internal static Space LoadMain(string basedir, string file)
    {
        var variables = Variables.FromDictionary(new Dictionary<string, string> { ["basedir"] = basedir });
        return Config.Load(Main, Path.GetFullPath(file, basedir), new LoadOptions { Variables = variables });
    }
}
