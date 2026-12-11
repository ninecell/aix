using Aix.Alc;
using Xunit;

namespace Aix.Cli.Tests;

public class BuildPathTests
{
    private const string NotFound = "aix: cannot find dotnet on PATH; install the .NET SDK to build projects";
    private static string DotnetName => OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("|missing|tools|")]
    public Task Run_找不到候选时不搜索当前目录(string? path)
    {
        return InTempDirectory(async () =>
        {
            WriteUnusableCandidate("."); // Finding this file would produce a different diagnostic.
            Directory.CreateDirectory("tools");
            if (OperatingSystem.IsWindows()) File.WriteAllText(Path.Combine("tools", "dotnet.cmd"), "@exit /b 0");
            await AssertBuild(path?.Replace('|', Path.PathSeparator), 1, NotFound);
        });
    }

    [Fact]
    public Task Run_耗尽PATH后报告第一个不可用候选()
    {
        return InTempDirectory(async () =>
        {
            WriteUnusableCandidate("first tools");
            WriteUnusableCandidate("second tools");
            var path = string.Join(Path.PathSeparator, "missing", Path.Combine(".", "first tools"), "second tools", "absent");
            var first = Path.GetFullPath(Path.Combine("first tools", DotnetName));
            var reason = OperatingSystem.IsWindows() ? "invalid executable format" : "permission denied";
            await AssertBuild(path, 1, $"aix: cannot start dotnet '{first}': {reason}");
        });
    }

    private static string GoodExecutable => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.SystemDirectory, "sort.exe") : "/bin/true";

    private sealed class GoodExecutableFactAttribute : FactAttribute
    {
        public GoodExecutableFactAttribute()
        {
            if (!File.Exists(GoodExecutable)) Skip = $"Requires {GoodExecutable}";
        }
    }

    [GoodExecutableFact]
    public Task Run_跳过缺失和不可用候选后启动有效候选()
    {
        return InTempDirectory(async () =>
        {
            var good = Path.Combine("good tools", DotnetName);
            Directory.CreateDirectory("good tools");
            File.Copy(GoodExecutable, DotnetName);
            if (OperatingSystem.IsWindows()) File.WriteAllText("build", ""); // sort.exe receives "build" as its input file.
            else File.SetUnixFileMode(DotnetName, UnixFileMode.UserRead | UnixFileMode.UserExecute);

            var missing = string.Join(Path.PathSeparator, "", "missing", "");
            await AssertBuild(missing, 1, NotFound); // Even a runnable dotnet in the current directory is ignored.
            File.Move(DotnetName, good);
            WriteUnusableCandidate("bad tools");
            await AssertBuild(string.Join(Path.PathSeparator, "missing", new string('x', 300), "bad tools", "good tools"), 0);
        });
    }

    private static void WriteUnusableCandidate(string directory)
    {
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, DotnetName);
        File.WriteAllText(file, "not a native executable");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(file, UnixFileMode.UserRead);
    }

    private static async Task AssertBuild(string? path, int exitCode, string? diagnostic = null)
    {
        var previousPath = Environment.GetEnvironmentVariable("PATH");
        var previousError = Console.Error;
        using var error = new StringWriter();
        try
        {
            Environment.SetEnvironmentVariable("PATH", path);
            Console.SetError(error);
            Assemblies.Clear();
            Assert.Equal(exitCode, await Aix.Run(["build"]));
            Assert.Equal(diagnostic is null ? "" : diagnostic + Environment.NewLine, error.ToString());
        }
        finally
        {
            Console.SetError(previousError);
            Environment.SetEnvironmentVariable("PATH", previousPath);
        }
    }

    private static async Task InTempDirectory(Func<Task> test)
    {
        var previousDir = Environment.CurrentDirectory;
        var source = Directory.CreateTempSubdirectory("aix-build-path-");
        try
        {
            Environment.CurrentDirectory = source.FullName;
            await test();
        }
        finally
        {
            Environment.CurrentDirectory = previousDir;
            Assemblies.Clear();
            source.Delete(true);
        }
    }
}
