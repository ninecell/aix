namespace Aix.Alc;

// 标识装载环境从创建到回收所处的阶段。
internal enum ContextState { Active, Retiring, Unloading, Unloaded, UnloadFailed }

// 同一环境的所有诊断快照共用这份身份，不引用加载器或程序集。
internal sealed record ContextIdentity(long Id, string Name);

// 记录已加载程序集的名称、版本和来源。SourceId 是实际加载它的环境编号。
internal sealed record AssemblyInfo(string Name, string Version, Guid Mvid, long SourceId);

// 描述环境的生命周期和已加载的程序集。保留查询结果不会妨碍环境回收。
internal sealed record ContextInfo(ContextIdentity Identity, ContextState State, bool IsCollectible,
    int ActiveAccesses, IReadOnlyList<AssemblyInfo> Assemblies)
{
    public long Id => Identity.Id;
    public string Name => Identity.Name;
    // 本环境借用的共享环境编号，包括尚未用到的来源，不含默认环境。
    public IReadOnlyList<long> SharedIds { get; init; } = [];
    // 唯一的共享来源编号。没有来源或有多个来源时为 null。
    public long? SharedId => SharedIds.Count == 1 ? SharedIds[0] : null;
    // 卸载时的错误信息。即使重试成功，仍保留首次失败的原因。
    public string? UnloadError { get; init; }
}
