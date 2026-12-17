using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Xunit;

// 用编译后的符号验证 Task.Run 诊断，既要找到真正的引用，也不能拦住同名业务方法。

namespace Aix.Analyzer.Tests;

public class TaskRunAnalyzerTests
{
    private const string Id = "AIX_HOT_TASK_RUN";
    private const string Message = "Ensure the task is awaited or managed throughout its lifetime.";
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
