namespace Aix.Core.Service;

// 起重复服务: 同一个 kind+identity 的服务已经在登记表里, 再来一次的从这里报。
// 两个门口都会抛它, 撞在哪个看运气:
//   Services 的 Exists 预检(赢家登记完才到的在这拦)
//   Runtime 构造期抢登记(并发双 New 的输家在这拦)
// 调用方按类型 catch 就行, 不用认消息文本。
// 只由框架构造, 业务不造它
public sealed class DuplicateServiceException : Exception
{
    internal DuplicateServiceException(string kind, Identity identity, string? className)
        : base($"Service already exists: {kind}<{identity}>{(className is null ? "" : $", class: {className}")}")
    {
        Kind = kind;
        Identity = identity;
    }

    // 重复的服务 kind
    public string Kind { get; }

    // 重复的实例标识(同一个 kind 起多个实例时靠它区分)
    public Identity Identity { get; }
}
