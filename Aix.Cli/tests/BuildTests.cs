using Aix.Alc;
using Aix.Cli.Commands;
using Aix.Cli.Runtime;
using Xunit;

namespace Aix.Cli.Tests;

public class BuildTests
{
    private static readonly DateTime Now = new(2025, 6, 7, 13, 27, 42, DateTimeKind.Local);

    [Fact]
    public void Build_只解析命令词_原始参数完整保留()
    {
        string[] args = ["BuIlD", "--no-restore", "a b.csproj", "-p:X=1", "--", ""];
        var ctx = new CliContext(args);
        Assert.Equal("BuIlD", ctx.PopWord());
        Assert.Null(ctx.PeekWord());
        Assert.Equal(args, ctx.Args);
    }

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
        var ctx = new CliContext([]);
        var app = new CommandInfo("game", "Game", "", []);
        var sub = new CommandInfo("build", "Game.Build", "", [new ActionInfo("Publish", "", [])]) { Path = "game build" };
        app.AddSub(sub);
        ctx.AddCommands([Discover.Resolve(typeof(Help))!, Discover.Resolve(typeof(Build))!, app]);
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
            File.WriteAllText("bad.dll", "not a managed dll");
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

    private static Task<int> Run(params string[] args) => Aix.Run(args).WaitAsync(TimeSpan.FromSeconds(30));

    [Fact]
    public Task 运行_build跳过扫描并返回真实构建的退出码() => InProject(async () =>
    {
        var previous = Environment.GetEnvironmentVariable("BuildNumber");
        try
        {
            Environment.SetEnvironmentVariable("BuildNumber", null);
            Assert.Equal(0, await Run("BuIlD", Project, "--no-restore"));
            Assert.InRange(int.Parse(Assert.Single(File.ReadAllLines(Output))), 0, 23 + 59 + 59);

            Environment.SetEnvironmentVariable("BuildNumber", "from-env");
            Assert.Equal(1, await Run("build", "--no-restore", Project, "-t:Fail", "-p:BuildNumber=from-cli"));
            // 非零退出码可能也是扫描坏 DLL 的错；文件里的新值证明失败目标确实执行了。
            Assert.Equal("from-cli", Assert.Single(File.ReadAllLines(Output)));
        }
        finally
        {
            Environment.SetEnvironmentVariable("BuildNumber", previous);
        }
    });

    [Fact]
    public Task 运行_build帮助不扫描也不构建() => InProject(async () =>
    {
        var previous = Console.Out;
        using var stdout = new StringWriter();
        try
        {
            Console.SetOut(stdout);
            Assert.Equal(0, await Run("HELP", "BUILD"));
            var page = stdout.ToString();
            Assert.Contains("Usage: aix build", page);
            stdout.GetStringBuilder().Clear();
            Assert.Equal(0, await Run("help", "--commands=build"));
            Assert.Equal(page, stdout.ToString());
            foreach (var args in new[] { new[] { "--commands=build", "help" }, new[] { "--commands=build" } })
            {
                stdout.GetStringBuilder().Clear();
                Assert.Equal(0, await Run(args));
                Assert.Equal(page, stdout.ToString());
            }
            Assert.Equal(2, await Run("--no-restore", "build"));
            Assert.False(File.Exists(Output));

            // 根帮助照常扫描；只检查 build 的清单行，不依赖对齐宽度或描述文案。
            File.Delete("bad.dll");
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
