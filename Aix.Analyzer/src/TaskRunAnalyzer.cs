using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace Aix.Analyzer;

[DiagnosticAnalyzer(LanguageNames.CSharp)]
internal sealed class TaskRunAnalyzer : DiagnosticAnalyzer
{
    // 只识别编译期已绑定的调用和方法组，不追踪动态调用，也不判断任务是否脱离了调用者。
    private static readonly DiagnosticDescriptor Rule = new(
        "AIXLAB001", "Direct Task.Run reference", "Direct reference to System.Threading.Tasks.Task.Run",
        "Experiment", DiagnosticSeverity.Warning, isEnabledByDefault: false);

    public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Rule];

    public override void Initialize(AnalysisContext context)
    {
        context.EnableConcurrentExecution();
        context.ConfigureGeneratedCodeAnalysis(
            GeneratedCodeAnalysisFlags.Analyze | GeneratedCodeAnalysisFlags.ReportDiagnostics);
        context.RegisterCompilationStartAction(Register);
    }

    private static void Register(CompilationStartAnalysisContext context)
    {
        // 从核心库找 Task，避免把源码里声明的同名类型当成系统类型。
        var core = context.Compilation.GetSpecialType(SpecialType.System_Object).ContainingAssembly;
        var task = core.GetTypeByMetadataName("System.Threading.Tasks.Task");
        if (task is null) return;

        context.RegisterOperationAction(op => Check(op, task), OperationKind.Invocation, OperationKind.MethodReference);
    }

    private static void Check(OperationAnalysisContext context, INamedTypeSymbol task)
    {
        var method = context.Operation switch
        {
            IInvocationOperation call => call.TargetMethod,
            IMethodReferenceOperation reference => reference.Method,
            _ => null
        };
        if (method?.Name != "Run" || !SymbolEqualityComparer.Default.Equals(method.ContainingType, task)) return;

        context.ReportDiagnostic(Diagnostic.Create(Rule, context.Operation.Syntax.GetLocation()));
    }
}
