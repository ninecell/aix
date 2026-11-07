using Aix.Core.Service;
using Proto;

namespace Aix.Core.Runtime;

// service runtime context

public class Context
{
    // proto 的 actor context,Call 用它把回调排回本服务的邮箱
    // internal:Proto 类型不进公共 API
    internal readonly IContext ActorContext;

    public readonly Identity Identity;

    public readonly string Kind;

    // internal 构造：参数带 proto 类型，不能出现在公共 API(硬性边界 #1)
    internal Context(string kind, Identity identity, IContext actorContext)
    {
        Kind = kind;
        Identity = identity;
        ActorContext = actorContext;
    }

    // current service reference
    public Reference Service { get; internal set; } = null!;


    // 全仓唯一写点:只允许 Runtime 派发调用
    internal static void Set(Context? c)
    {
        AsyncLocal.Value = c;
    }

    #region static fields

    // 可全局引用的 context 变量
    private static readonly AsyncLocal<Context?> AsyncLocal = new();

    // 获取当前服务的上下文对象(可安全的调用)
    public static Context? Current => AsyncLocal.Value;

    #endregion
}
