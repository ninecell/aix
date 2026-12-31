namespace Aix.Alc;

// 标识装载环境从创建到回收所处的阶段。
internal enum ContextState { Active, Retiring, Unloading, Unloaded, UnloadFailed }

// 保存环境的唯一编号和诊断名称，供该环境的所有快照共用，不引用加载器或程序集。
internal sealed record ContextIdentity(long Id, string Name);

// 记录程序集名称、版本和提供方编号。计划项表示预定来源，实际装载项表示已解析的来源。
internal sealed record AssemblyInfo(string Name, string Version, Guid Mvid, long SourceId);

// 装载环境的诊断快照，用于检查哪些程序集已加载、它们来自哪里，以及还有多少次访问尚未结束。
// 说明：Active 仅表示环境接受新访问，不表示它一定允许其他环境借用。
internal sealed record ContextInfo(ContextIdentity Identity, ContextState State, bool IsCollectible,
    int ActiveAccesses, IReadOnlyList<AssemblyInfo> Assemblies)
{
    public long Id => Identity.Id;
    public string Name => Identity.Name;
    // 是否允许普通使用者取得新的共享借用，不包含受限范围内的授权。
    public bool AllowsSharing { get; init; }
    // 单个环境详情中列出的计划项，包含尚未首次加载的程序集，不保留映像。
    public IReadOnlyList<AssemblyInfo> Planned { get; init; } = [];
    // 已取得借用凭证的环境编号，包括尚未加载任何依赖的来源，不含默认环境。
    public IReadOnlyList<long> SharedIds { get; init; } = [];
    // 唯一的共享来源编号。没有来源或有多个来源时为 null。
    public long? SharedId => SharedIds.Count == 1 ? SharedIds[0] : null;
    // 卸载时的错误信息。即使重试成功，仍保留首次失败的原因。
    public string? UnloadError { get; init; }
}
