using Aix.Alc;
using Aix.Cmd;
using Aix.Cli.Commands;
using Xunit;

namespace Aix.Cli.Tests;

public class BuildTests
{
    private static readonly DateTime Now = new(2025, 6, 7, 13, 27, 42, DateTimeKind.Local);

    [Fact]
    public void StartInfo_保留每个参数和标准流()
    {
        string[] tail = ["project with spaces.proj", "-p:BuildNumber=007", "--", "", "a\"b", "same", "same"];
        var info = Build.StartInfo(tail, Now);

        Assert.Equal("dotnet", info.FileName);
        Assert.Equal(tail.Prepend("build"), info.ArgumentList);
        Assert.Empty(info.Arguments);
        Assert.False(info.UseShellExecute);
        Assert.False(info.RedirectStandardInput);
        Assert.False(info.RedirectStandardOutput);
        Assert.False(info.RedirectStandardError);
    }

    [Theory]
    [InlineData(null, "82")]
    [InlineData("", "82")]
    [InlineData("007", "007")]
    [InlineData(" ", " ")]
    public void StartInfo_只给子进程补缺省BuildNumber(string? inherited, string expected)
    {
        var previous = Environment.GetEnvironmentVariable("BuildNumber");
        try
        {
            Environment.SetEnvironmentVariable("BuildNumber", inherited);
            var info = Build.StartInfo(["-p:BuildNumber=cli"], Now);
            var midnight = Build.StartInfo([], Now.Date);

            Assert.Equal(expected, info.Environment["BuildNumber"]);
            Assert.Equal(string.IsNullOrEmpty(inherited) ? "0" : inherited, midnight.Environment["BuildNumber"]);
            Assert.Equal(new[] { "build" }, midnight.ArgumentList);
            Assert.Equal(inherited, Environment.GetEnvironmentVariable("BuildNumber"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("BuildNumber", previous);
        }
    }

    [Fact]
    public async Task 帮助_业务子命令也叫build_仍显示指定动作()
    {
        var publish = new ActionInfo("Publish", "", []);
        var sub = new CommandInfo("build", "Game.Build", "", [publish]) { Path = "game build" };
        var app = new CommandInfo("game", "Game", "", []) { Children = [sub] };
        var ctx = new Context([], new Dictionary<string, CommandInfo> { [app.Name] = app });
        var previous = Console.Out;
        using var stdout = new StringWriter();
        try
        {
            Console.SetOut(stdout);
            Assert.Equal(0, await new Help(ctx).ShowUsage(["game", "build", "Publish"]));
            Assert.Equal($"Usage: aix game build Publish [options]{Environment.NewLine}", stdout.ToString());
        }
        finally
        {
            Console.SetOut(previous);
        }
    }

    private const string Project = "probe project.proj";
    private const string Output = "observed.txt";

    private static async Task InProject(Func<Task> test)
    {
        var cwd = Directory.GetCurrentDirectory();
        var dir = Directory.CreateTempSubdirectory("aix-build-");
        try
        {
            Assemblies.Clear();
            Directory.SetCurrentDirectory(dir.FullName);
            File.WriteAllText(Project, """
                <Project DefaultTargets="Build">
                  <Target Name="Build">
                    <WriteLinesToFile File="observed.txt" Lines="$(BuildNumber)" Overwrite="true" />
                  </Target>
                  <Target Name="Fail" DependsOnTargets="Build">
                    <Error Text="Intentional test failure" />
                  </Target>
                </Project>
                """);
            await test();
        }
        finally
        {
            Directory.SetCurrentDirectory(cwd);
            Assemblies.Clear();
            dir.Delete(true);
        }
    }

    private static Task<int> Run(params string[] args)
    {
        Assemblies.Clear(); // 每次 Run 都模拟一个新进程，只扫描一次。
        return Aix.Run(args).WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public Task 运行_build返回真实构建的退出码() => InProject(async () =>
    {
        var previous = Environment.GetEnvironmentVariable("BuildNumber");
        try
        {
            Environment.SetEnvironmentVariable("BuildNumber", null);
            Assert.Equal(0, await Run("BuIlD", Project, "--no-restore"));
            Assert.InRange(int.Parse(Assert.Single(File.ReadAllLines(Output))), 0, 23 + 59 + 59);

            Environment.SetEnvironmentVariable("BuildNumber", "from-env");
            Assert.Equal(1, await Run("build", "--no-restore", Project, "-t:Fail", "-p:BuildNumber=from-cli"));
            // 文件里的新值证明退出码来自失败目标，显式 MSBuild 属性也传到了子进程。
            Assert.Equal("from-cli", Assert.Single(File.ReadAllLines(Output)));
        }
        finally
        {
            Environment.SetEnvironmentVariable("BuildNumber", previous);
        }
    });

    [Fact]
    public Task 运行_build把Run原样当项目目录传给dotnet() => InProject(async () =>
    {
        Directory.CreateDirectory("Run");
        File.Move(Project, Path.Combine("Run", Project));
        Assert.Equal(Command.Ok, await Run("build", "Run", "--no-restore"));
        Assert.True(File.Exists(Path.Combine("Run", Output)));
    });

    [Theory]
    [InlineData("build")]
    [InlineData("help")]
    public Task 运行_坏dll阻止构建及构建帮助(string command) => InProject(async () =>
    {
        var bad = Path.GetFullPath("bad.dll");
        File.WriteAllText(bad, "not a managed dll");
        var (oldOut, oldErr) = (Console.Out, Console.Error);
        using var stdout = new StringWriter();
        using var stderr = new StringWriter();
        try
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
            var code = await Run(command, command == "build" ? Project : "build");
            Assert.Equal(Command.Error, code);
            Assert.Empty(stdout.ToString());
            Assert.Equal($"aix: invalid assembly '{bad}' (bad dll format){Environment.NewLine}", stderr.ToString());
            Assert.False(File.Exists(Output));
        }
        finally
        {
            Console.SetOut(oldOut);
            Console.SetError(oldErr);
        }
    });

    [Fact]
    public Task 运行_build帮助不构建() => InProject(async () =>
    {
        var previous = Console.Out;
        using var stdout = new StringWriter();
        try
        {
            Console.SetOut(stdout);
            Assert.Equal(0, await Run("HELP", "BUILD"));
            var page = stdout.ToString();
            Assert.StartsWith("Usage: aix build [arguments...]", page);
            Assert.DoesNotContain("--args", page);
            stdout.GetStringBuilder().Clear();
            Assert.Equal(0, await Run("help", "--commands=build"));
            Assert.Equal(page, stdout.ToString());
            Assert.False(File.Exists(Output));

            // 根帮助也列出 build，不依赖对齐宽度或描述文案。
            stdout.GetStringBuilder().Clear();
            Assert.Equal(0, await Run("help"));
            Assert.Matches(@"(?m)^  build(?:\s|$)", stdout.ToString());
        }
        finally
        {
            Console.SetOut(previous);
        }
    });
}
