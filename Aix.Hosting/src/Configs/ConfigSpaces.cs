namespace Aix.Hosting.Configs;

// 配置空间名约定：Aix.Hosting 里装载的一方和读取的一方共用这几个名字，别处不自造
internal static class ConfigSpaces
{
    // 节点配置（conf/<node>.toml）装进这个空间
    public const string Main = "main";
}
