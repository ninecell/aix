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
        var options = new BuildOptions(Project, "Release Candidate", true, ["BuildNumber=007", "Note=a=b c", "Empty="]);
        var info = Build.StartInfo(options, Now);

        Assert.Equal("dotnet", info.FileName);
        Assert.Equal(new[]
        {
            "build", "./" + Project, "-c", "Release Candidate", "--no-restore",
            "-p:BuildNumber=007", "-p:Note=a=b c", "-p:Empty="
        }, info.ArgumentList);
        Assert.Empty(info.Arguments);
        Assert.False(info.UseShellExecute);
        Assert.False(info.RedirectStandardInput);
        Assert.False(info.RedirectStandardOutput);
        Assert.False(info.RedirectStandardError);
    }

    [Theory]
    [InlineData("-t:Fail")]
    [InlineData("--help")]
    [InlineData("@args.rsp")]
    [InlineData("/p:FailBuild=true")]
    public void StartInfo_目标始终是路径(string target)
    {
        var info = Build.StartInfo(new BuildOptions(target), Now);
        Assert.Equal(2, info.ArgumentList.Count);
        var path = info.ArgumentList[1];
        Assert.StartsWith("./", path);
        Assert.Equal(Path.GetFullPath(target), Path.GetFullPath(path));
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
            var info = Build.StartInfo(new BuildOptions(Property: ["BuildNumber=cli"]), Now);
            var midnight = Build.StartInfo(new BuildOptions(NoRestore: false), Now.Date);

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
        var ctx = new CommandContext([], new Dictionary<string, CommandInfo> { [app.Name] = app });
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
                                           <WriteLinesToFile File="observed.txt" Lines="$(BuildNumber);$(Configuration);Note=$(Note)" Overwrite="true" />
                                           <Error Condition="'$(FailBuild)' == 'true'" Text="Intentional test failure" />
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
    public Task 运行_build返回真实构建的退出码()
    {
        return InProject(async () =>
        {
            var previous = Environment.GetEnvironmentVariable("BuildNumber");
            try
            {
                Environment.SetEnvironmentVariable("BuildNumber", null);
                Assert.Equal(0, await Run("BuIlD", "--noRestore"));
                Assert.InRange(int.Parse(File.ReadAllLines(Output)[0]), 0, 23 + 59 + 59);

                Environment.SetEnvironmentVariable("BuildNumber", "from-env");
                Assert.Equal(1, await Run("build", "--target=" + Project, "--configuration=Release Candidate",
                    "--noRestore=true",
                    "--property=BuildNumber=from-cli", "--property=Note=a=b c", "--property=FailBuild=true"));
                Assert.Equal(new[] { "from-cli", "Release Candidate", "Note=a=b c" }, File.ReadAllLines(Output));
            }
            finally
            {
                Environment.SetEnvironmentVariable("BuildNumber", previous);
            }
        });
    }

    [Fact]
    public Task 运行_每个property只设置一个属性且保留原值()
    {
        return InProject(async () =>
        {
            const string note = "value;FailBuild=true,second=%3B\"end";
            Assert.Equal(Command.Ok, await Run("build", "--noRestore", "--property=Note=" + note));
            Assert.Equal("Note=" + note, File.ReadAllLines(Output)[^1]);
        });
    }

    [Fact]
    public Task 运行_build可显式指定带空格的目录()
    {
        return InProject(async () =>
        {
            var dir = Directory.CreateDirectory("selected project");
            File.Copy(Project, Path.Combine(dir.FullName, Project));
            Assert.Equal(Command.Ok, await Run("build", "--target=" + dir.FullName, "--noRestore"));
            Assert.True(File.Exists(Path.Combine(dir.FullName, Output)));
            Assert.False(File.Exists(Output));
        });
    }

    [Theory]
    [InlineData("build")]
    [InlineData("help")]
    public Task 运行_坏dll阻止构建及构建帮助(string command)
    {
        return InProject(async () =>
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
                var code = await Run(command, command == "build" ? "--target=" + Project : "build");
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
    }

    private static readonly string BuildHelp = string.Join(Environment.NewLine,
        "Usage: aix build [options]",
        "build C# project/solution.",
        "",
        "Options:",
        "  --configuration  build configuration (string, optional)",
        "  --noRestore      skip restoring dependencies (bool, default: false)",
        "  --property       MSBuild property (Name=Value) (string[], optional, repeatable)",
        "  --target         project or solution path (string, optional)", "");

    [Theory]
    [InlineData("--unknown")]
    [InlineData("--help")]
    [InlineData(Project)]
    [InlineData("Run")]
    [InlineData("-c")]
    [InlineData("-t:Fail")]
    [InlineData("-p:BuildNumber=1")]
    [InlineData("--no-restore")]
    [InlineData("--property=MissingEquals")]
    [InlineData("--property==value")]
    [InlineData("--property= =value")]
    [InlineData("--configuration=--help")]
    [InlineData("--target=")]
    [InlineData("--target= \t")]
    public Task 运行_build拒绝无效输入不启动子进程(string arg)
    {
        return InProject(async () =>
        {
            var previousPath = Environment.GetEnvironmentVariable("PATH");
            var previousError = Console.Error;
            using var error = new StringWriter();
            try
            {
                Environment.SetEnvironmentVariable("PATH",
                    ""); // A launch attempt would report the missing SDK instead.
                Console.SetError(error);
                Assert.Equal(Command.Invalid, await Run("build", arg));
                Assert.Contains("try 'aix help build'", error.ToString());
                Assert.EndsWith(BuildHelp, error.ToString());
                Assert.False(File.Exists(Output));
            }
            finally
            {
                Console.SetError(previousError);
                Environment.SetEnvironmentVariable("PATH", previousPath);
            }
        });
    }

    // BuildOptions 的参数按 C# 命名大写开头(位置记录括号里的参数就是属性),报错里印的是选项名:小写开头
    [Theory]
    [InlineData("invalid value 'maybe' for option --noRestore", "--noRestore=maybe")]
    [InlineData("option --target given multiple times", "--target=a", "--target=b")]
    public Task 运行_build报错印小写开头的选项名(string message, params string[] args)
    {
        return InProject(async () =>
        {
            var previousError = Console.Error;
            using var error = new StringWriter();
            try
            {
                Console.SetError(error);
                Assert.Equal(Command.Invalid, await Run(["build", .. args]));
                Assert.StartsWith($"aix: {message}, try 'aix help build'{Environment.NewLine}", error.ToString());
                Assert.EndsWith(BuildHelp, error.ToString());
                Assert.False(File.Exists(Output));
            }
            finally
            {
                Console.SetError(previousError);
            }
        });
    }

    [Fact]
    public Task 运行_build帮助不构建()
    {
        return InProject(async () =>
        {
            var previous = Console.Out;
            using var stdout = new StringWriter();
            try
            {
                Console.SetOut(stdout);
                Assert.Equal(0, await Run("HELP", "BUILD"));
                var page = stdout.ToString();
                Assert.Equal(BuildHelp, page);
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
}
