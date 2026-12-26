using System.Collections.Immutable;
using Aix.Hot;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

// 报告对系统 Task.Run 的直接调用和方法组引用。
// 说明：按编译器绑定的符号识别别名和同名方法，不追踪动态调用，也不判断任务是否受管理。

namespace Aix.Analyzer;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
internal sealed class TaskRunAnalyzer : DiagnosticAnalyzer
{
    // 定义默认关闭的 Task.Run 实验诊断。
    private static readonly DiagnosticDescriptor Descriptor = Rules.TaskRun.ToDescriptor(enabledByDefault: false);

    // 列出分析器可报告的诊断，供编译器识别和配置。
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptor];

    // 启用并发分析，并将生成代码纳入检查和报告范围。
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(
            GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(Register);
    }

    // 为当前编译注册对系统 Task.Run 调用和方法引用的检查。
    private static void Register(CompilationStartAnalysisContext context)
    {
        // 从核心库找 Task，避免把源码里声明的同名类型当成系统类型。
        var core = context.Compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly;
        var task = core.GetTypeByMetadataName("System.Threading.Tasks.Task");
        if (task is null) return;

        context.RegisterOperationAction(op => Check(op, task), OperationKind.Invocation, OperationKind.MethodReference);
    }

    // 只在引用系统 Task.Run 的表达式上报告诊断。
    private static void Check(OperationAnalysisContext context, INamedTypeSymbol task)
    {
        var method = context.Operation switch
        {
            IInvocationOperation call => call.TargetMethod,
            IMethodReferenceOperation reference => reference.Method,
            _ => null
        };
        if (method?.Name != "Run" || !SymbolEqualityComparer.Default.Equals(method.ContainingType, task)) return;

        context.ReportDiagnostic(Diagnostic.Create(Descriptor, context.Operation.Syntax.GetLocation()));
    }
}
