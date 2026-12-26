namespace Aix.Alc;

// 标识装载环境的用途。
internal enum ContextKind { Default, Shared, Service, Temporary }

// 标识装载环境从创建到回收所处的阶段。
internal enum ContextState { Active, Retiring, Unloading, Unloaded, UnloadFailed, Candidate }

// 记录已加载程序集的名称、版本和来源。SourceId 是实际加载它的环境编号。
internal sealed record AssemblyInfo(string Name, string Version, Guid Mvid, long SourceId);

// 描述一次查询时的环境状态、使用者和程序集列表。
// 说明：查询结果不持有运行中的程序集或加载器，不会妨碍回收。
internal sealed record ContextInfo(long Id, ContextKind Kind, string Owner, long InstanceId, long Generation,
    ContextState State, bool IsCollectible, int ActiveAccesses, IReadOnlyList<AssemblyInfo> Assemblies)
{
    // 本环境借用的共享环境编号，包括尚未用到的来源，不含默认环境。
    public IReadOnlyList<long> SharedIds { get; init; } = [];
    // 唯一的共享来源编号。没有来源或有多个来源时为 null。
    public long? SharedId => SharedIds.Count == 1 ? SharedIds[0] : null;
    // 当前环境要替换或已经替换的旧环境编号。
    public long? ReplacesId { get; init; }
    // 卸载时的错误信息。即使重试成功，仍保留首次失败的原因。
    public string? UnloadError { get; init; }
}
