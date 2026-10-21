using System.Text.RegularExpressions;
using Aix.Cli;
using Xunit;

namespace Aix.Cli.Tests;

public class ProgramTests
{
    // MinVer 未打 tag 时也会给出 0.0.0-aix.0 这样的合法版本号
    private static readonly Regex SemVerStart = new(@"^\d+\.\d+\.\d+", RegexOptions.CultureInvariant);

    private static (int ExitCode, string Stdout, string Stderr) Run(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exitCode = Program.Run(args, stdout, stderr);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    [Fact]
    public void 运行_无参数打印用法并成功退出()
    {
        var (exitCode, stdout, stderr) = Run();
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("Usage: aix <command>", stdout);
    }

    [Fact]
    public void 运行_help参数与无参数输出一致()
    {
        var (exitCode, stdout, _) = Run("--help");
        Assert.Equal(0, exitCode);
        Assert.Contains("Usage: aix <command>", stdout);
    }

    [Fact]
    public void 运行_version参数打印SemVer版本号()
    {
        var (exitCode, stdout, stderr) = Run("--version");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Matches(SemVerStart, stdout.Trim());
    }

    [Fact]
    public void 运行_未知命令报错到stderr并以1退出()
    {
        var (exitCode, stdout, stderr) = Run("bogus");
        Assert.Equal(1, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("unknown command 'bogus'", stderr);
    }
}
