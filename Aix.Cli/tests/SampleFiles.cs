namespace Aix.Cli.Tests;

internal static class SampleFiles
{
    // 样例与测试输出都在 artifacts/bin/<工程>/<配置> 下，必须读同一配置的产物。
    internal static string Dll(string name) => Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
        "..", "..", name, new DirectoryInfo(AppContext.BaseDirectory).Name, $"{name}.dll"));
}
