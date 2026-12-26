namespace Aix.Service.Messaging;

/// <summary>
///     表示服务调用失败，包括处理出错、等待超时、目标不可用或响应无效。
///     说明：可根据 <see cref="Code" /> 区分失败原因，决定是否重试或使用默认值。
/// </summary>
public class CallException : Exception
{
    ///     <summary>服务处理请求时发生内部错误。</summary>
    public const string Internal = "internal";

    ///     <summary>等待响应超时。</summary>
    public const string Timeout = "timeout";

    ///     <summary>目标服务不存在或正在停止。</summary>
    public const string Unavailable = "unavailable";

    ///     <summary>响应无法解码或类型与请求声明不符。</summary>
    public const string BadReply = "bad_reply";

    // 根据错误码和原因创建调用异常，可保留原始异常。
    internal CallException(string code, string message, Exception? inner = null) : base(message, inner)
    {
        Code = code;
    }

    ///     <summary>标识失败原因的错误码。收到 <see cref="Error" /> 时沿用其中的错误码。</summary>
    public string Code { get; }
}
