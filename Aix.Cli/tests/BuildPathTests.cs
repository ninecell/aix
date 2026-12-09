using Aix.Alc;
using Xunit;

namespace Aix.Cli.Tests;

public class BuildPathTests
{
    [Fact]
    public async Task Run_只从显式PATH目录启动dotnet()
    {
        var previousPath = Environment.GetEnvironmentVariable("PATH");
        var previousDir = Environment.CurrentDirectory;
        var previousError = Console.Error;
        var source = Directory.CreateTempSubdirectory("aix-build-path-");
        using var error = new StringWriter();
        try
        {
            Assemblies.Clear();
            Environment.CurrentDirectory = source.FullName;
            Console.SetError(error);
            var name = OperatingSystem.IsWindows() ? "dotnet.exe" : "dotnet";
            File.Copy(OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "where.exe") : "/bin/false", name);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(name, UnixFileMode.UserRead | UnixFileMode.UserExecute);

            Directory.CreateDirectory("tools");
            File.WriteAllText(Path.Combine("tools", OperatingSystem.IsWindows() ? "dotnet.cmd" : name), "not executable");
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(Path.Combine("tools", name), UnixFileMode.UserRead);
            var prefix = string.Join(Path.PathSeparator, "", "missing", "tools", "");
            Environment.SetEnvironmentVariable("PATH", prefix);
            Assert.Equal(1, await Aix.Run(["build", "probe.proj"]));
            Assert.Equal("aix: cannot find dotnet on PATH; install the .NET SDK to build projects", error.ToString().TrimEnd());

            File.WriteAllText("probe.proj", """
                <Project DefaultTargets="Build"><Target Name="Build"><Touch Files="built" AlwaysCreate="true" /></Target></Project>
                """);
            Assemblies.Clear();
            Environment.SetEnvironmentVariable("PATH", prefix + previousPath);
            Assert.Equal(0, await Aix.Run(["build", "probe.proj", "--no-restore"]));
            Assert.True(File.Exists("built"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("PATH", previousPath);
            Console.SetError(previousError);
            Environment.CurrentDirectory = previousDir;
            Assemblies.Clear();
            source.Delete(true);
        }
    }
}
