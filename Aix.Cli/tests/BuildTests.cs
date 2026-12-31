using Aix.Cli.Builtin;
using Aix.Cmd;
using Xunit;

namespace Aix.Cli.Tests;

// 验证构建命令保留参数边界和退出码，并在显示帮助或输入无效时跳过构建。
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
        using var commands = Commands.Scan(Alc.Assemblies.Scan([AppContext.BaseDirectory]));
        using var stdout = new StringWriter();
        var ctx = new CommandContext([]) { Output = stdout };
        Assert.Equal(0, await new Help(ctx).ShowUsage(["game", "build", "Publish"]));
        Assert.Equal($"Usage: aix game build Publish [options]{Environment.NewLine}", stdout.ToString());
    }

    private const string Project = "probe project.proj";
    private const string Output = "observed.txt";

    // 在临时项目中运行测试，通过项目写出的文件检查实际收到的构建属性。
    private static async Task InProject(Func<Task> test)
    {
        var cwd = Directory.GetCurrentDirectory();
        var dir = Directory.CreateTempSubdirectory("aix-build-");
        try
        {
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
            dir.Delete(true);
        }
    }

    private static Task<(int ExitCode, string Stdout, string Stderr)> Run(params string[] args) =>
        AixTests.Launch(Environment.CurrentDirectory, args);

    [Fact]
    public Task 运行_build返回真实构建的退出码()
    {
        return InProject(async () =>
        {
            var first = await AixTests.Launch(Environment.CurrentDirectory, ["BuIlD", "--noRestore"],
                start => start.Environment.Remove("BuildNumber"));
            Assert.Equal(0, first.ExitCode);
            Assert.InRange(int.Parse(File.ReadAllLines(Output)[0]), 0, 23 + 59 + 59);

            var second = await AixTests.Launch(Environment.CurrentDirectory,
                ["build", "--target=" + Project, "--configuration=Release Candidate", "--noRestore=true",
                    "--property=BuildNumber=from-cli", "--property=Note=a=b c", "--property=FailBuild=true"],
                start => start.Environment["BuildNumber"] = "from-env");
            Assert.Equal(1, second.ExitCode);
            Assert.Equal(new[] { "from-cli", "Release Candidate", "Note=a=b c" }, File.ReadAllLines(Output));
        });
    }

    [Fact]
    public Task 运行_每个property只设置一个属性且保留原值()
    {
        return InProject(async () =>
        {
            const string note = "value;FailBuild=true,second=%3B\"end";
            Assert.Equal(Command.Ok, (await Run("build", "--noRestore", "--property=Note=" + note)).ExitCode);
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
            Assert.Equal(Command.Ok, (await Run("build", "--target=" + dir.FullName, "--noRestore")).ExitCode);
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
            var (code, stdout, stderr) = await Run(command, command == "build" ? "--target=" + Project : "build");
            Assert.Equal(Command.Error, code);
            Assert.Empty(stdout);
            Assert.Equal($"aix: invalid assembly '{bad}' (bad dll format){Environment.NewLine}", stderr);
            Assert.False(File.Exists(Output));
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
            // 清空搜索路径，若误启动构建就会报告找不到 dotnet。
            var result = await AixTests.Launch(Environment.CurrentDirectory, ["build", arg],
                start => start.Environment["PATH"] = "");
            Assert.Equal(Command.Invalid, result.ExitCode);
            Assert.Contains("try 'aix help build'", result.Stderr);
            Assert.EndsWith(BuildHelp, result.Stderr);
            Assert.False(File.Exists(Output));
        });
    }

    // BuildOptions 的位置参数以大写字母开头，错误信息应使用首字母小写的选项名。
    [Theory]
    [InlineData("invalid value 'maybe' for option --noRestore", "--noRestore=maybe")]
    [InlineData("option --target given multiple times", "--target=a", "--target=b")]
    public Task 运行_build报错印小写开头的选项名(string message, params string[] args)
    {
        return InProject(async () =>
        {
            var result = await Run(["build", .. args]);
            Assert.Equal(Command.Invalid, result.ExitCode);
            Assert.StartsWith($"aix: {message}, try 'aix help build'{Environment.NewLine}", result.Stderr);
            Assert.EndsWith(BuildHelp, result.Stderr);
            Assert.False(File.Exists(Output));
        });
    }

    [Fact]
    public Task 运行_build帮助不构建()
    {
        return InProject(async () =>
        {
            var first = await Run("HELP", "BUILD");
            Assert.Equal(0, first.ExitCode);
            Assert.Equal(BuildHelp, first.Stdout);
            var second = await Run("help", "--commands=build");
            Assert.Equal(0, second.ExitCode);
            Assert.Equal(first.Stdout, second.Stdout);
            Assert.False(File.Exists(Output));

            // 根命令列表只需包含 build，断言不依赖列宽或说明文字。
            var root = await Run("help");
            Assert.Equal(0, root.ExitCode);
            Assert.Matches(@"(?m)^  build(?:\s|$)", root.Stdout);
        });
    }
}
