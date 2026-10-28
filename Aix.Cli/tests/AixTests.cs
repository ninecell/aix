using System.Text.RegularExpressions;
using Aix.Cli;
using Aix.Cli.Commands;
using Xunit;

namespace Aix.Cli.Tests;

public class AixTests
{
    // MinVer 未打 tag 时也会给出 0.0.0-aix.0 这样的合法版本号
    private static readonly Regex SemVerStart = new(@"^\d+\.\d+\.\d+", RegexOptions.CultureInvariant);

    private static async Task<(int ExitCode, string Stdout, string Stderr)> Run(params string[] args)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var exitCode = await Aix.Run(args, stdout, stderr);
        return (exitCode, stdout.ToString(), stderr.ToString());
    }

    [Fact]
    public async Task 运行_无参数打印用法并成功退出()
    {
        var (exitCode, stdout, stderr) = await Run();
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("Usage: aix <command>", stdout);
    }

    [Fact]
    public async Task 运行_help参数与无参数输出一致()
    {
        var (exitCode, stdout, _) = await Run("--help");
        Assert.Equal(0, exitCode);
        Assert.Contains("Usage: aix <command>", stdout);
    }

    [Fact]
    public async Task 运行_version命令打印SemVer版本号()
    {
        var (exitCode, stdout, stderr) = await Run("version");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Matches(SemVerStart, stdout.Trim());
    }

    [Fact]
    public async Task 运行_未知命令报错到stderr并以2退出()
    {
        var (exitCode, stdout, stderr) = await Run("bogus");
        Assert.Equal(2, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("unknown command 'bogus'", stderr);
    }

    [Fact]
    public async Task 运行_命令清单按名字排序()
    {
        var (_, stdout, _) = await Run();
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

    [Fact]
    public async Task 运行_默认动作用参数默认值()
    {
        var (exitCode, stdout, stderr) = await Run("start-demo");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("run node=game port=3600 debug=False", stdout);
    }

    [Fact]
    public async Task 运行_动作词分发并绑定选项()
    {
        var (exitCode, stdout, stderr) = await Run("start-demo", "kickoff", "--userid=7");
        Assert.Equal(0, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("kickoff 7", stdout);
    }

    [Fact]
    public async Task 运行_缺必填选项报用法错()
    {
        var (exitCode, stdout, stderr) = await Run("start-demo", "kickoff");
        Assert.Equal(2, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("missing required option --userid", stderr);
    }

    [Fact]
    public async Task 运行_未知动作与未知选项报用法错()
    {
        var (exitCode, stdout, stderr) = await Run("start-demo", "bogus-action");
        Assert.Equal(2, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("unknown action 'bogus-action'", stderr);

        var (code2, out2, err2) = await Run("start-demo", "--nope=1");
        Assert.Equal(2, code2);
        Assert.Empty(out2);
        Assert.Contains("unknown option --nope", err2);
    }

    [Fact]
    public async Task 运行_动作抛异常按运行错一行报错退1()
    {
        var (exitCode, stdout, stderr) = await Run("start-demo", "boom");
        Assert.Equal((int)CommandBase.Err, exitCode);
        Assert.Empty(stdout);
        // 一行 = 异常类型 + 消息,不带堆栈(堆栈帧以缩进的 at 开头)
        Assert.Contains("aix: InvalidOperationException: boom", stderr);
        Assert.DoesNotContain("   at ", stderr);
    }

    [Fact]
    public async Task 运行_AIX_DEBUG时动作异常带堆栈()
    {
        Environment.SetEnvironmentVariable("AIX_DEBUG", "1");
        try
        {
            var (exitCode, _, stderr) = await Run("start-demo", "boom");
            Assert.Equal((int)CommandBase.Err, exitCode);
            Assert.Contains("boom", stderr);
            Assert.Contains("   at ", stderr);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AIX_DEBUG", null);
        }
    }

    [Fact]
    public async Task 运行_缺动作词报错并附该命令用法()
    {
        var (exitCode, stdout, stderr) = await Run("no-default");
        Assert.Equal((int)CommandBase.Invalid, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("command 'no-default' requires an action", stderr);
        Assert.Contains("try 'aix help no-default'", stderr);
        // 用法页跟着错误一起出来:动作清单直接列在眼前,不用再敲一次 help
        Assert.Contains("Actions:", stderr);
        Assert.Contains("Alpha", stderr);
        Assert.Contains("Beta", stderr);
    }

    [Fact]
    public async Task 运行_help带命令名打印该命令用法()
    {
        var (exitCode, stdout, stderr) = await Run("help", "start-demo");
        Assert.Equal((int)CommandBase.Ok, exitCode);
        Assert.Empty(stderr);
        Assert.Contains("Usage: aix start-demo <action> [options]", stdout);
        Assert.Contains("演示命令", stdout);
        Assert.Contains("Kickoff", stdout);
        // 选项行:描述、类型、必填与默认值都有
        Assert.Contains("--node", stdout);
        Assert.Contains("节点名", stdout);
        Assert.Contains("(string, default: game)", stdout);
        Assert.Contains("(int, default: 3600)", stdout);
        Assert.Contains("(bool, default: false)", stdout);
        Assert.Contains("(int, required)", stdout); // kickoff 的 userid
    }

    [Fact]
    public async Task 运行_help带未知命令名报用法错()
    {
        var (exitCode, stdout, stderr) = await Run("help", "bogus");
        Assert.Equal((int)CommandBase.Invalid, exitCode);
        Assert.Empty(stdout);
        Assert.Contains("unknown command 'bogus'", stderr);
    }
}
