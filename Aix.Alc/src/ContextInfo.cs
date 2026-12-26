namespace Aix.Alc;

internal enum ContextKind { Default, Shared, Service, Temporary }

internal enum ContextState { Active, Retiring, Unloading, Unloaded, UnloadFailed, Candidate }

// SourceId 是真正拥有该程序集的环境，不一定是发起解析的环境。
internal sealed record AssemblyInfo(string Name, string Version, Guid Mvid, long SourceId);

// 管理查询只返回值，不把程序集、类型或上下文交给查询结果长期持有。
internal sealed record ContextInfo(long Id, ContextKind Kind, string Owner, long InstanceId, long Generation,
    ContextState State, bool IsCollectible, int ActiveAccesses, IReadOnlyList<AssemblyInfo> Assemblies)
{
    // 创建时借用的共享环境，尚未解析程序集也能查到。默认环境无需借用。
    public IReadOnlyList<long> SharedIds { get; init; } = [];
    public long? SharedId => SharedIds.Count == 1 ? SharedIds[0] : null;
    public long? ReplacesId { get; init; }
    // 状态只说明卸载和回收进度。即使重试后已回收，仍保留卸载时捕获的错误。
    public string? UnloadError { get; init; }
}
