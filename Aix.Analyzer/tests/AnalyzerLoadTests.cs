using System.Diagnostics;
using Xunit;

// 在独立进程中验证样例工程能否加载分析器并执行检查。
// 说明：独立编译能避免测试进程中已加载的程序集掩盖依赖文件缺失的问题。

namespace Aix.Analyzer.Tests;

public class AnalyzerLoadTests : IDisposable
{
    // 隔离每个样例的工具文件、编译配置和输出。
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-analyzer-");

    public void Dispose()
    {
        _dir.Delete(true);
    }

    // 验证样例工程只输出自身的程序集，显式启用规则后能报告 Task.Run 调用。
    // 说明：缺少规则库时，编译应指出缺失的文件，而不是在分析器执行时出错。
    [Theory]
    [InlineData(true, false, null)]
    [InlineData(true, true, "AIX_HOT_TASK_RUN")]
    [InlineData(false, true, "CS0006")]
    public async Task 显式导入分析器_缺少依赖不能静默通过(bool includeHot, bool enabled, string? expectedError)
    {
        PrepareSample(includeHot: includeHot, enabled: enabled);
        var (code, output) = await Build();

        Assert.DoesNotContain("AD0001", output);
        if (expectedError is not null)
        {
            Assert.NotEqual(0, code);
            Assert.Contains($"error {expectedError}:", output);
            if (!includeHot) Assert.Contains("Aix.Hot.dll", output);
            return;
        }

        Assert.True(code == 0, output);
        Assert.DoesNotContain("AIX_HOT_TASK_RUN", output);
        var files = new DirectoryInfo(Path.Combine(_dir.FullName, "bin")).GetFiles("*.dll", SearchOption.AllDirectories);
        Assert.Equal("Sample.dll", Assert.Single(files).Name);
    }

    // 编译被配置为跳过分析时，应报 AIXBUILD001，而不是源码诊断。
    [Theory]
    [InlineData("Game.Sample", "Debug", "-p:RunAnalyzers=false")]
    [InlineData("Aix.Sample", "Release", "-p:RunAnalyzers=false")]
    [InlineData("Game.Sample", "Release", "-p:RunAnalyzersDuringBuild=false")]
    [InlineData("Aix.Sample", "Debug", "-p:IsImplicitlyTriggeredBuild=true")]
    [InlineData("Game.Sample", "Debug", "-p:DesignTimeBuild=true;RunAnalyzers=false")]
    public async Task 编译时跳过分析器_不论工程和配置都拒绝(string name, string configuration, string property)
    {
        PrepareSample(name);
        var (code, output) = await Build(property, "-c", configuration);
        Assert.NotEqual(0, code);
        Assert.Contains("error AIXBUILD001: Aix requires analyzers during compilation. " +
                        "Set RunAnalyzers=true and OptimizeImplicitlyTriggeredBuild=false.", output);
        Assert.DoesNotContain("AIX_HOT_TASK_RUN", output);
    }

    // 多个开关同时设置时，以编译器是否实际运行分析为准，不能误报跳过检查。
    [Theory]
    [InlineData("-p:RunAnalyzers=true", "-p:RunAnalyzersDuringBuild=false")]
    [InlineData("-p:IsImplicitlyTriggeredBuild=true", "-p:OptimizeImplicitlyTriggeredBuild=false")]
    public async Task 编译器最终执行分析_由实验规则报告源码位置(string first, string second)
    {
        PrepareSample();
        var (code, output) = await Build(first, second);
        Assert.NotEqual(0, code);
        Assert.Contains("error AIX_HOT_TASK_RUN:", output);
        Assert.DoesNotContain("AIXBUILD001", output);
    }

    // 只提取参数并不编译源码，关闭分析器也应成功。
    [Fact]
    public async Task 设计期只获取编译参数_不要求运行分析器()
    {
        PrepareSample();
        var (code, output) = await Build("-t:Compile", "-p:DesignTimeBuild=true",
            "-p:SkipCompilerExecution=true", "-p:ProvideCommandLineArgs=true", "-p:RunAnalyzers=false");
        Assert.True(code == 0, output);
    }

    // 准备独立编译的样例，可控制是否提供规则库和启用实验诊断。
    private void PrepareSample(string name = "Sample", bool includeHot = true, bool enabled = true)
    {
        CopyTools(_dir, includeHot);
        WriteSample(_dir, enabled, name);
    }

    // 复制分析器的交付文件，可省略规则库来模拟缺少依赖。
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

    // 生成显式导入分析器的样例工程，并按需将实验诊断设为错误。
    private static void WriteSample(DirectoryInfo dir, bool enabled, string name)
    {
        // 临时目录不在仓库内，使用与测试工程一致的开发工具版本。
        File.Copy(Path.Combine(AppContext.BaseDirectory, "global.json"), Path.Combine(dir.FullName, "global.json"));
        // 样例没有外部包，不需要访问用户配置的包源。
        File.WriteAllText(Path.Combine(dir.FullName, "NuGet.Config"),
            "<configuration><packageSources><clear/></packageSources></configuration>");
        File.WriteAllText(Path.Combine(dir.FullName, $"{name}.csproj"), """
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
        if (enabled) config += "[*.cs]\ndotnet_diagnostic.AIX_HOT_TASK_RUN.severity = error\n";
        File.WriteAllText(Path.Combine(dir.FullName, ".editorconfig"), config);
    }

    // 在独立进程中编译样例，返回退出码和合并后的标准输出与错误输出。
    // 注意：等待超过 30 秒会终止整个进程树并抛出取消异常。
    private async Task<(int Code, string Output)> Build(params string[] args)
    {
        using var process = new Process();
        process.StartInfo = new ProcessStartInfo("dotnet")
        {
            ArgumentList = { "build", "-v:q" },
            WorkingDirectory = _dir.FullName,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        foreach (var arg in args) process.StartInfo.ArgumentList.Add(arg);
        // 子进程还原时不和外层 dotnet test 争用 NuGet 配置锁。
        process.StartInfo.Environment["NUGET_SCRATCH"] = Path.Combine(_dir.FullName, "scratch");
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
