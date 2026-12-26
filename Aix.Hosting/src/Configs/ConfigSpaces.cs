using Aix.Conf;

namespace Aix.Hosting.Configs;

// 管理节点的主配置空间。
internal static class ConfigSpaces
{
    // 存放节点配置和附加配置的空间名称。
    public const string Main = "main";

    // 将指定文件加载到主配置空间，并提供 basedir 配置变量。
    // 说明：相对路径以节点基准目录为准。
    internal static Space LoadMain(string basedir, string file)
    {
        var variables = Variables.FromDictionary(new Dictionary<string, string> { ["basedir"] = basedir });
        return Config.Load(Main, Path.GetFullPath(file, basedir), new LoadOptions { Variables = variables });
    }
}
