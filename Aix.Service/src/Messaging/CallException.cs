namespace Aix.Service.Messaging;

/// <summary>
///     调用别的服务没拿到结果时抛出：对方处理时出错、超时、对方不存在、回信类型不对，统一是这一种。
///     业务一般不用接：不接的话，当前这条消息到此为止，服务接着处理下一条；
///     只有想降级（比如对方出错时改用默认值）才 catch 它，按 <see cref="Code" /> 区分原因。
/// </summary>
public class CallException : Exception
{
    /// <summary>对方处理时出错。</summary>
    public const string Internal = "internal";

    /// <summary>等回信超时。</summary>
    public const string Timeout = "timeout";

    /// <summary>对方不存在：没起，或者已经停了。</summary>
    public const string Unavailable = "unavailable";

    /// <summary>回信的类型不对。</summary>
    public const string BadReply = "bad_reply";

    // 只由框架构造。业务处理失败时抛自己的异常就行, 框架会转成 Error 回给调用方
    internal CallException(string code, string message, Exception? inner = null) : base(message, inner)
    {
        Code = code;
    }

    /// <summary>错误码：上面四个之一；对方回的 Error 带什么码，这里就是什么码。</summary>
    public string Code { get; }
}
