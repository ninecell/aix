using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

// 验证只报告系统 Task.Run 的引用，并准确标出对应的源码。

namespace Aix.Analyzer.Tests;

public class TaskRunAnalyzerTests
{
    private const string Id = "AIX_HOT_TASK_RUN";
    private const string Message = "Ensure the task is awaited or managed throughout its lifetime.";
    // 为样例编译提供系统 Task 所在的核心库。
    private static readonly MetadataReference Core = MetadataReference.CreateFromFile(typeof(object).Assembly.Location);

    [Fact]
    public void 实验规则_默认关闭并说明热更影响()
    {
        var descriptor = Assert.Single(new TaskRunAnalyzer().SupportedDiagnostics);
        Assert.Equal(Id, descriptor.Id);
        Assert.Equal("Direct Task.Run reference", descriptor.Title.ToString());
        Assert.Equal(Message, descriptor.MessageFormat.ToString());
        Assert.Equal("An unfinished task may continue executing old code, modify shared state or prevent the old assembly from unloading.",
            descriptor.Description.ToString());
        Assert.Equal("Aix.Hot", descriptor.Category);
        Assert.Equal(DiagnosticSeverity.Warning, descriptor.DefaultSeverity);
        Assert.False(descriptor.IsEnabledByDefault);
    }

    // 使用别名、生成代码或等待任务完成，都不应漏报直接引用。
    [Theory]
    [InlineData("Task.Run(() => {})", "Sample.cs")]
    [InlineData("Jobs.Run(() => 1)", "Sample.cs")]
    [InlineData("Task.Run(() => {})", "Sample.g.cs")]
    public async Task 直接调用_定位到调用表达式(string call, string file)
    {
        var source = $$"""
            using System.Threading.Tasks;
            using Jobs = System.Threading.Tasks.Task;
            class Sample { async Task Work() { await {{call}}; } }
            """;
        var diagnostics = await Analyze(source, file);
        AssertReference(diagnostics, file, call);
    }

    // 尚未调用的委托也引用了系统方法，诊断应只标出 Task.Run。
    [Fact]
    public async Task 方法组转委托_定位到方法引用()
    {
        const string source = """
            using System;
            using System.Threading.Tasks;
            class Sample { Func<Action, Task> Work = Task.Run; }
            """;
        var diagnostics = await Analyze(source);
        AssertReference(diagnostics, "Sample.cs", "Task.Run");
    }

    [Fact]
    public async Task 同名方法不报告()
    {
        const string source = """
            class Task { public static void Run() {} }
            class Sample { void Work() { Task.Run(); } }
            """;
        Assert.Empty(await Analyze(source));
    }

    // 连命名空间都相同时，仍应根据类型来源排除样例自行声明的 Task。
    [Fact]
    public async Task 源码声明完整同名类型不报告()
    {
        const string source = """
            namespace System.Threading.Tasks;
            class Task { public static void Run() {} }
            class Sample { void Work() { Task.Run(); } }
            """;
        Assert.Empty(await Analyze(source));
    }

    [Fact]
    public async Task 系统Task的其他方法不报告()
    {
        const string source = """
            using System.Threading.Tasks;
            class Sample { Task Work() => Task.Delay(1); }
            """;
        Assert.Empty(await Analyze(source));
    }

    // 用同一段源码对照默认和显式启用两种配置，只有后者应报错。
    [Fact]
    public async Task 默认不启用实验诊断()
    {
        const string source = """
            using System.Threading.Tasks;
            class Sample { void Work() { _ = Task.Run(() => {}); } }
            """;
        Assert.Empty(await Analyze(source, enabled: false));
        AssertReference(await Analyze(source), "Sample.cs", "Task.Run(() => {})");
    }

    // 编译样例并返回分析器诊断，不包含编译器自身的诊断。
    // 说明：测试默认将实验规则设为错误；enabled 为 false 时保留分析器的默认设置。
    private static async Task<ImmutableArray<Diagnostic>> Analyze(
        string source, string file = "Sample.cs", bool enabled = true)
    {
        var options = new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary);
        if (enabled)
        {
            var rules = options.SpecificDiagnosticOptions.Add(Id, ReportDiagnostic.Error);
            options = options.WithSpecificDiagnosticOptions(rules);
        }

        var syntax = CSharpSyntaxTree.ParseText(source, path: file);
        var compilation = CSharpCompilation.Create("Sample", [syntax], [Core], options);
        Assert.DoesNotContain(compilation.GetDiagnostics(), d => d.Severity == DiagnosticSeverity.Error);
        return await compilation.WithAnalyzers([new TaskRunAnalyzer()]).GetAnalyzerDiagnosticsAsync();
    }

    // 验证只有一条预期诊断，且标出的文件和表达式与样例一致。
    private static void AssertReference(ImmutableArray<Diagnostic> diagnostics, string file, string expression)
    {
        var diagnostic = Assert.Single(diagnostics);
        Assert.Equal(Id, diagnostic.Id);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
        Assert.Equal(Message, diagnostic.GetMessage());
        var syntax = Assert.IsAssignableFrom<SyntaxTree>(diagnostic.Location.SourceTree);
        Assert.Equal(file, syntax.FilePath);
        Assert.Equal(expression, syntax.GetText().ToString(diagnostic.Location.SourceSpan));
    }
}
