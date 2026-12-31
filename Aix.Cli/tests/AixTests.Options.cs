using System.Runtime.Loader;
using Aix.Cmd;
using Xunit;

namespace Aix.Cli.Tests;

// 验证外部命令的选项按构造函数声明绑定，显示帮助或输入无效时不创建选项对象。
public partial class AixTests
{
    // 在临时目录中运行包含外部样例命令的程序，结束后删除该目录。
    private static async Task<(int ExitCode, string Stdout, string Stderr)> RunHot(params string[] args)
    {
        var dir = HotDeployDir();
        try { return await RunIn(dir, args); }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task 选项帮助_只读热侧构造参数_不装载也不构造()
    {
        if (await TestProcess.Fork(this)) return;
        var before = ContextIds();
        var (code, page, error) = await RunHot("help", "option-probe", "Show");
        Assert.Empty(error);
        Assert.Equal(Command.Ok, code);
        var rows = page.Split(Environment.NewLine).Where(line => line.TrimStart().StartsWith("--"));
        Assert.Equal(
            ["--fallback (Fast|Slow, default: Slow)", "--modes (Fast|Slow[], optional, repeatable)",
             "--source source name (string, required)"],
            rows.Select(line => string.Join(" ", line.Split(' ', StringSplitOptions.RemoveEmptyEntries))));
        Assert.DoesNotContain("settings constructed", page);
        AssertNoNewContext(before);
        Assert.DoesNotContain(AssemblyLoadContext.Default.Assemblies, a => a.GetName().Name == "SampleHot");
    }

    [Theory]
    [InlineData("input::Slow", "--source=input")]
    [InlineData("input:Slow,Fast:Fast", "--modes=slow", "--fallback=FAST", "--source=input", "--modes=Fast")]
    public async Task 选项类_按构造函数声明顺序绑定(string expected, params string[] args)
    {
        var (code, output, error) = await RunHot(["option-probe", "Show", .. args]);
        Assert.Empty(error);
        Assert.Equal(Command.Ok, code);
        Assert.Equal($"settings constructed{Environment.NewLine}{expected}{Environment.NewLine}", output);
    }

    [Theory]
    [InlineData("missing required option --source")]
    [InlineData("unknown option --extra", "--source=input", "--extra=1")]
    [InlineData("unexpected argument 'extra'", "--source=input", "extra")]
    [InlineData("invalid value 'bad' for option --modes", "--source=input", "--modes=Fast", "--modes=bad")]
    public async Task 错误输入_不执行选项构造函数或动作(string message, params string[] args)
    {
        var (code, output, error) = await RunHot(["option-probe", "Show", .. args]);
        Assert.Equal(Command.Invalid, code);
        Assert.Contains(message, error);
        Assert.Empty(output);
    }

    [Theory]
    [InlineData("3..8")]
    [InlineData("9..1", "--end=1", "--start=9")]
    public async Task 记录结构体选项_无实参用构造函数默认值(string expected, params string[] args)
    {
        var (code, output, error) = await RunHot(["option-probe", "Span", .. args]);
        Assert.Empty(error);
        Assert.Equal(Command.Ok, code);
        Assert.Equal($"{expected}{Environment.NewLine}", output);
    }
}
