using System.Collections.Immutable;
using Aix.Hot;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

// 标出对系统 Task.Run 的直接调用和方法组引用，提醒核实任务是否有人等待或管理。
// 说明：实验诊断默认关闭。启用后也会报告通过别名引用、出现在生成代码中或已用 await 等待的调用。
// 注意：只检查编译器能确定目标方法的引用，不追踪动态调用，也不判断任务是否受管理。

namespace Aix.Analyzer;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
internal sealed class TaskRunAnalyzer : DiagnosticAnalyzer
{
    // 定义默认关闭的 Task.Run 实验诊断。
    private static readonly DiagnosticDescriptor Descriptor = Rules.TaskRun.ToDescriptor(enabledByDefault: false);

    // 列出分析器可报告的诊断，供编译器识别和配置。
    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Descriptor];

    // 为每次编译注册 Task.Run 检查，范围包括生成的代码。
    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(
            GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(Register);
    }

    // 为当前编译确定系统 Task 类型，并注册调用和方法引用检查。
    // 说明：核心库中找不到 Task 时跳过本次检查。
    private static void Register(CompilationStartAnalysisContext context)
    {
        // 从核心库找 Task，避免把源码里声明的同名类型当成系统类型。
        var core = context.Compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly;
        var task = core.GetTypeByMetadataName("System.Threading.Tasks.Task");
        if (task is null) return;

        context.RegisterOperationAction(op => Check(op, task), OperationKind.Invocation, OperationKind.MethodReference);
    }

    // 核对调用或方法引用的目标，确认是系统 Task.Run 后在对应表达式上报告诊断。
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
