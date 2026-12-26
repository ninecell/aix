namespace Aix.Cli.Tests;

// 定位与测试使用相同构建配置的样例程序集。
internal static class SampleFiles
{
    // 根据样例工程名获取程序集的绝对路径。
    // 说明：样例与测试输出都位于 artifacts/bin/<工程>/<配置> 下。
    internal static string Dll(string name) => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
        "..", "..", name, new DirectoryInfo(AppContext.BaseDirectory).Name, $"{name}.dll"));
}
