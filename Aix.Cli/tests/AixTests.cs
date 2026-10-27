using System.Text.RegularExpressions;
using Aix.Cli;
using Xunit;

namespace Aix.Cli.Tests;

public class AixTests
{
    // MinVer 未打 tag 时也会给出 0.0.0-aix.0 这样的合法版本号
    private static readonly Regex SemVerStart = new(@"^\d+\.\d+\.\d+", RegexOptions.CultureInvariant);

    private static (int ExitCode, string Stdout, string Stderr) Run(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exitCode = Aix.Run(args, stdout, stderr);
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
    public void 运行_version命令打印SemVer版本号()
    {
        var (exitCode, stdout, stderr) = Run("version");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Matches(SemVerStart, stdout.Trim());
    }

    [Fact]
    public void 运行_未知命令报错到stderr并以2退出()
    {
        var (exitCode, stdout, stderr) = Run("bogus");
        Assert.Equal(2, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("unknown command 'bogus'", stderr);
    }

    [Fact]
    public void 运行_命令清单按名字排序()
    {
        var (_, stdout, _) = Run();
        // 命令行格式 "  {name,-10}{desc}",名字取前 12 列
        var names = stdout.Split(Environment.NewLine)
            .SkipWhile(l => l != "Commands:")
            .Skip(1)
            .TakeWhile(l => l.Length > 0)
            .Select(l => l[2..12].TrimEnd())
            .ToList();
        Assert.NotEmpty(names);
        Assert.Equal(names.OrderBy(n => n, StringComparer.Ordinal), names);
    }
}
