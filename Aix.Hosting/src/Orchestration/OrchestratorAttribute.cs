namespace Aix.Hosting.Orchestration;

/// <summary>指定节点启动时填写配置和服务清单的编排方法。</summary>
/// <param name="nodeType">节点配置中的 [node].type，例如 game，不区分大小写。</param>
/// <remarks>注意：每种节点类型只能有一个入口，必须是同步、非泛型的 public static void 方法，且只接收一个 Orchestration 参数。</remarks>
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class OrchestratorAttribute(string nodeType) : Attribute
{
    // 使用此编排方法的节点类型。
    public string NodeType { get; } = nodeType;
}
