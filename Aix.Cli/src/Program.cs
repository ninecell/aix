using System.Reflection;

namespace Aix.Cli;

/// <summary>
/// aix 命令行工具的入口，目前只有骨架：<c>--version</c> 报版本、无参数或 <c>--help</c> 打用法，
/// 真正的命令随后续迭代挂进来。分发逻辑全在 <see cref="Run"/> 里，不碰 Console 全局状态——
/// 输出流和退出码都从参数进出，测试可以直接调用。
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        return Run(args, Console.Out, Console.Error);
    }

    /// <summary>解析参数并执行对应命令。</summary>
    /// <param name="args">命令行参数（不含程序名）。</param>
    /// <param name="stdout">正常输出流。</param>
    /// <param name="stderr">错误输出流。</param>
    /// <returns>进程退出码：0 成功，1 未知命令。</returns>
    internal static int Run(string[] args, TextWriter stdout, TextWriter stderr)
    {
        switch (args.FirstOrDefault())
        {
            case null or "--help":
                stdout.Write(Usage);
                return 0;
            case "--version":
                stdout.WriteLine(Version);
                return 0;
            default:
                stderr.WriteLine($"aix: unknown command '{args[0]}', try 'aix --help'");
                return 1;
        }
    }

    /// <summary>工具版本，取自程序集 informational version（MinVer 从 git tag 推导）；形如 1.0.100-aix.1。</summary>
    internal static string Version =>
        typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion.Split('+')[0]
        ?? "0.0.0";

    private const string Usage =
        """
        aix — ninecell game server framework CLI (skeleton)

        Usage: aix <command> [options]

        Commands are under construction; available now:
          --help       print this usage
          --version    print the tool version
        """;
}
