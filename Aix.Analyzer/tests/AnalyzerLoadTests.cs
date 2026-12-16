using System.Diagnostics;
using Xunit;

// 在独立编译进程中验证交付文件，避免测试进程已加载的依赖掩盖漏件。

namespace Aix.Analyzer.Tests;

public class AnalyzerLoadTests
{
    [Theory]
    [InlineData(true, false, null)]
    [InlineData(true, true, "AIXLAB001")]
    [InlineData(false, true, "CS0006")]
    public async Task 显式导入分析器_缺少依赖不能静默通过(bool includeHot, bool enabled, string? expectedError)
    {
        var dir = Directory.CreateTempSubdirectory("aix-analyzer-");
        try
        {
            CopyTools(dir, includeHot);
            WriteSample(dir, enabled);
            var (code, output) = await Build(dir);

            Assert.DoesNotContain("AD0001", output);
            if (expectedError is not null)
            {
                Assert.NotEqual(0, code);
                Assert.Contains($"error {expectedError}:", output);
                if (!includeHot) Assert.Contains("Aix.Hot.dll", output);
                return;
            }

            Assert.True(code == 0, output);
            var files = new DirectoryInfo(Path.Combine(dir.FullName, "bin")).GetFiles("*.dll", SearchOption.AllDirectories);
            Assert.Equal("Sample.dll", Assert.Single(files).Name);
        }
        finally
        {
            dir.Delete(true);
        }
    }

    private static void CopyTools(DirectoryInfo dir, bool includeHot)
    {
        var output = new DirectoryInfo(AppContext.BaseDirectory);
        var source = Path.Combine(output.FullName, "..", "..", "Aix.Analyzer", output.Name);
        var tools = dir.CreateSubdirectory("tools");
        foreach (var name in new[] { "Aix.Analyzer.targets", "Aix.Analyzer.dll", "Aix.Hot.dll" })
        {
            if (!includeHot && name == "Aix.Hot.dll") continue;
            File.Copy(Path.Combine(source, name), Path.Combine(tools.FullName, name));
        }
    }

    private static void WriteSample(DirectoryInfo dir, bool enabled)
    {
        // 临时目录不在仓库内，使用与测试工程一致的开发工具版本。
        File.Copy(Path.Combine(AppContext.BaseDirectory, "global.json"), Path.Combine(dir.FullName, "global.json"));
        // 样例没有外部包，不需要访问用户配置的包源。
        File.WriteAllText(Path.Combine(dir.FullName, "NuGet.Config"),
            "<configuration><packageSources><clear/></packageSources></configuration>");
        File.WriteAllText(Path.Combine(dir.FullName, "Sample.csproj"), """
            <Project Sdk="Microsoft.NET.Sdk">
              <PropertyGroup>
                <TargetFramework>net10.0</TargetFramework>
                <RestoreConfigFile>$(MSBuildProjectDirectory)/NuGet.Config</RestoreConfigFile>
                <UseSharedCompilation>false</UseSharedCompilation>
              </PropertyGroup>
              <Import Project="tools/Aix.Analyzer.targets"/>
            </Project>
            """);
        File.WriteAllText(Path.Combine(dir.FullName, "Sample.cs"), """
            using System.Threading.Tasks;
            class Sample { Task Work() => Task.Run(() => {}); }
            """);
        var config = "root = true\n";
        if (enabled) config += "[*.cs]\ndotnet_diagnostic.AIXLAB001.severity = error\n";
        File.WriteAllText(Path.Combine(dir.FullName, ".editorconfig"), config);
    }

    private static async Task<(int Code, string Output)> Build(DirectoryInfo dir)
    {
        using var process = new Process();
        process.StartInfo = new ProcessStartInfo("dotnet", "build Sample.csproj -v:q")
        {
            WorkingDirectory = dir.FullName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        // 子进程还原时不和外层 dotnet test 争用 NuGet 配置锁。
        process.StartInfo.Environment["NUGET_SCRATCH"] = Path.Combine(dir.FullName, "scratch");
        process.StartInfo.Environment["DOTNET_CLI_UI_LANGUAGE"] = "en-US";
        process.Start();
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
            throw;
        }
        return (process.ExitCode, await stdout + await stderr);
    }
}
