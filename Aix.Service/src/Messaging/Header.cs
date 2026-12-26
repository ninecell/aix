namespace Aix.Service.Messaging;

// 提供对消息头各项内容的只读访问。
public readonly struct Header
{
    private readonly IReadOnlyDictionary<string, string>? _inner;

    // 根据已有的键值表创建消息头，传入 null 表示没有消息头。
    internal Header(IReadOnlyDictionary<string, string>? inner)
    {
        _inner = inner;
    }

    // 消息头中记录的来源，未指定时为 null。
    public string? From => this["from"];

    // 按名称读取消息头，找不到时返回 null。
    public string? this[string key] => _inner?.GetValueOrDefault(key);
}
