using Proto;

namespace Aix.Service.Messaging;

// 利用 proto.actor 的 header 构造 aix header

public readonly struct Header
{
    private readonly MessageHeader? _inner;

    internal Header(MessageHeader? inner)
    {
        _inner = inner;
    }

    public string? From => this["from"];

    // 提供 header["key"] 的语法
    public string? this[string key] => _inner?.GetOrDefault(key);
}
