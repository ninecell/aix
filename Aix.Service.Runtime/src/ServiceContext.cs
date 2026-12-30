using Aix.Core;
using Aix.Logging;
using Aix.Service.Messaging;
using Microsoft.Extensions.Logging;
using Proto;

namespace Aix.Service.Runtime;

// 提供当前服务的身份、自身引用、请求回复和日志记录功能。
// 说明：同一个 Actor 在热更新前后使用同一个上下文。

public class ServiceContext : IServiceContext
{
    // 保存当前异步执行流程所属的服务上下文。
    private static readonly AsyncLocal<IServiceContext?> AsyncLocal = new();

    // 提供当前消息及其发送方信息，并负责将响应发回。
    private readonly IContext _actorContext;
    // 供运行时访问当前 Actor 的消息处理上下文。
    internal IContext ActorContext => _actorContext;

    // 按服务身份命名的日志记录器。
    private readonly ILogger _logger;

    // 在日志记录器尚未就绪时报告错误。
    private readonly Exception _loggerNotInit = new("logger not initialized");

    // 记录本次请求已回复的目标，避免手动回复后又自动发送一次。
    private PID? _lastReplyTo;

    // 为指定服务建立上下文，并创建指向自身的引用。
    internal ServiceContext(IServiceIdentity identity, IContext actorContext)
    {
        Identity = identity;
        _actorContext = actorContext;
        Self = new ServiceReference(actorContext.System, identity, actorContext.Self);
        // 使用完整服务身份作为日志分类名，便于按服务筛选日志。
        _logger = Logging.LoggerFactory.Create($"{Identity}");
    }

    // 获取当前异步执行流程的服务上下文，未设置时返回 null。
    public static IServiceContext? Current => AsyncLocal.Value;


    // 表示是否已经向当前请求的发送方回复。
    internal bool Replied => _actorContext.Sender is { } s && s.Equals(_lastReplyTo);

    // 当前服务实例的身份。
    public IServiceIdentity Identity { get; }

    // 指向当前服务实例的引用。
    public IServiceReference Self { get; }

    // 设置当前异步执行流程的服务上下文，传入 null 时清除。
    internal static void Set(IServiceContext? c)
    {
        AsyncLocal.Value = c;
    }

    // 清除上一次请求的回复记录，避免同一发送方的新请求被误判为重复回复。
    internal void BeginRequest()
    {
        _lastReplyTo = null;
    }

    // 记录请求或回调处理异常，若有发送方且尚未回复，则向其返回错误。
    public void Fail(Exception e)
    {
        Error error;
        var messageType = _actorContext.Message?.GetType().Name;
        Error(e, "call failed: {MessageType} {Reason}", messageType, e.Message);
        if (e is CallException call)
            // 调用其他服务失败时保留原错误码，便于上层区分失败原因。
            error = new Error(call.Code, call.Message);
        else
            error = new Error(CallException.Internal, e.Message);

        // 手动回复后再发生异常，只记录日志，不能覆盖已返回的结果。
        if (_actorContext.Sender is not null && !Replied) Respond(error);
    }

    // 向当前请求的发送方返回结果，重复回复只记录错误。
    // 注意：Send 没有等待回复的发送方，不能调用此方法。
    // ReSharper disable once MemberCanBePrivate.Global
    public void Respond(IResponse response)
    {
        var sender = _actorContext.Sender;
        if (sender is null) throw new Exception("cannot respond result to 'Send()' call.");

        var messageType = response.GetType().Name;
        if (sender.Equals(_lastReplyTo))
        {
            Error("duplicated reply to '{lastReplyTo}', message:{messageType}", _lastReplyTo, messageType);
            return;
        }

        // 错误响应是双方共享的类型，即使业务编解码失败也要能直接返回。
        if (_actorContext.Message is EncodedRequest && response is not Messaging.Error)
        {
            if (_actorContext.Actor is not ServiceActor { Codec: { } codec })
                throw new InvalidOperationException("Missing response codec");
            var (id, bytes) = codec.Encode(response);
            response = new EncodedResponse(id, bytes);
        }

        _lastReplyTo = sender;
        _actorContext.Respond(response);
    }

    #region log methods

    // 记录调试信息。
    public void Debug(string template, params object?[] args)
    {
        if (_logger == null) throw _loggerNotInit;
        _logger.Debug(template, args);
    }

    // 记录调试信息和相关异常。
    public void Debug(Exception? e, string template, params object?[] args)
    {
        if (_logger == null) throw _loggerNotInit;
        _logger.Debug(e, template, args);
    }

    // 记录服务运行信息。
    public void Info(string template, params object?[] args)
    {
        if (_logger == null) throw _loggerNotInit;
        _logger.Info(template, args);
    }

    // 记录服务运行信息和相关异常。
    public void Info(Exception? e, string template, params object?[] args)
    {
        if (_logger == null) throw _loggerNotInit;
        _logger.Info(e, template, args);
    }

    // 记录服务警告。
    public void Warn(string template, params object?[] args)
    {
        if (_logger == null) throw _loggerNotInit;
        _logger.Warn(template, args);
    }

    // 记录服务警告和相关异常。
    public void Warn(Exception? e, string template, params object?[] args)
    {
        if (_logger == null) throw _loggerNotInit;
        _logger.Warn(e, template, args);
    }

    // 记录服务错误。
    public void Error(string template, params object?[] args)
    {
        if (_logger == null) throw _loggerNotInit;
        _logger.Error(template, args);
    }

    // 记录服务错误和相关异常。
    public void Error(Exception? e, string template, params object?[] args)
    {
        if (_logger == null) throw _loggerNotInit;
        _logger.Error(e, template, args);
    }

    #endregion
}
