using Aix.Core.Service;

namespace Aix.Core.Runtime;

// service runtime context

public partial class Context(string kind, Identity identity)
{
    public string Kind = kind;

    public Identity Identity = identity;

    // sender 邮戳,构造时算一次,盖戳零分配
    public string Sender { get; } = $"{kind}:{identity}";

    // current service
    public Reference Self { get; internal set; } = null!;

    private static readonly AsyncLocal<Context?> _current = new();

    // 获取当前服务的上下文对象(可安全的调用)
    public static Context? Current => _current.Value;

    // 全仓唯一写点:只允许 Runtime 派发调用
    internal static void Set(Context? c)
    {
        _current.Value = c;
    }
}
