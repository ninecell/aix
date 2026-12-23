namespace Aix.Service.Messaging;

public readonly struct Header
{
    private readonly IReadOnlyDictionary<string, string>? _inner;

    internal Header(IReadOnlyDictionary<string, string>? inner)
    {
        _inner = inner;
    }

    public string? From => this["from"];

    // 提供 header["key"] 的语法
    public string? this[string key] => _inner?.GetValueOrDefault(key);
}
