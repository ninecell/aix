using Aix.Core;
using Aix.Logging;
using Aix.Service.Messaging;
using Microsoft.Extensions.Logging;
using Proto;

namespace Aix.Service.Runtime;

// Service 运行时上下文，脱离 service 环境无法存在
// 在 Runtime 中初始化

public class ServiceContext : IServiceContext
{
    // 可全局引用的 context 变量
    private static readonly AsyncLocal<IServiceContext?> AsyncLocal = new();

    private readonly IContext _actorContext;
    internal IContext ActorContext => _actorContext;

    private readonly ILogger _logger;

    private readonly Exception _loggerNotInit = new("logger not initialized");

    // 最后一条消息回复给了谁
    // 用来防止以下情况：
    // - 被调方法: 使用 Context.Respond()
    // - 方法又返回了非 null 的数据
    // 此时会造成多个返回结果给调用者
    private PID? _lastReplyTo;

    // internal 构造：参数带 proto 类型，不能出现在公共 API(硬性边界 #1)
    internal ServiceContext(IServiceIdentity identity, IContext actorContext)
    {
        Identity = identity;
        _actorContext = actorContext;
        Self = new ServiceReference(actorContext.System, identity, actorContext.Self);
        // logger 的名字决定怎么给这个服务调级别: [logging.level] 配置和 Logger.SetLevel 都是从名字开头起,
        // 按点号一段一段往短了匹配(配 Game.Room 就管得到 Game.Room.room-5)。
        _logger = Logging.LoggerFactory.Create($"{Identity}");
    }

    // 获取当前服务的上下文对象(可安全的调用)
    public static IServiceContext? Current => AsyncLocal.Value;


    // 当前这条请求回过信了吗：拿信封上的请求方对账本
    internal bool Replied => _actorContext.Sender is { } s && s.Equals(_lastReplyTo);

    public IServiceIdentity Identity { get; }

    public IServiceReference Self { get; }

    // 全仓唯一写点:只允许 Runtime 派发调用
    internal static void Set(IServiceContext? c)
    {
        AsyncLocal.Value = c;
    }

    // 新请求进门，账本清零（Dispatch 的 Request 分支第一行调）
    internal void BeginRequest()
    {
        _lastReplyTo = null;
    }

    // 处理消息出错时统一走这里, Message.Call 的回调出错也走这里:
    // 记日志; 有人在等回信, 就给它回 Error, 让对方马上在调用处抛 CallException, 不用干等到超时
    public void Fail(Exception e)
    {
        Error error;
        var messageType = _actorContext.Message?.GetType().Name;
        Error(e, "call failed: {MessageType} {Reason}", messageType, e.Message);
        if (e is CallException call)
            // 调别的服务失败: 错误码和原因原样往上传。
            // 带上异常记 Warn, 堆栈里能看到是哪一行发起的调用; 对方处理时出错的完整堆栈, 对方自己已经记过
            error = new Error(call.Code, call.Message);
        else
            error = new Error(CallException.Internal, e.Message);

        // 有人在等、而且这条请求还没回过信, 才回 Error;
        // 已经回过的(比如手动回了信之后又抛异常), 请求方已经拿到结果了, 只记日志
        if (_actorContext.Sender is not null && !Replied) Respond(error);
    }

    // 将处理结果返回给调用者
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

    public void Debug(string template, params object?[] args)
    {
        if (_logger == null) throw _loggerNotInit;
        _logger.Debug(template, args);
    }

    public void Debug(Exception? e, string template, params object?[] args)
    {
        if (_logger == null) throw _loggerNotInit;
        _logger.Debug(e, template, args);
    }

    public void Info(string template, params object?[] args)
    {
        if (_logger == null) throw _loggerNotInit;
        _logger.Info(template, args);
    }

    public void Info(Exception? e, string template, params object?[] args)
    {
        if (_logger == null) throw _loggerNotInit;
        _logger.Info(e, template, args);
    }

    public void Warn(string template, params object?[] args)
    {
        if (_logger == null) throw _loggerNotInit;
        _logger.Warn(template, args);
    }

    public void Warn(Exception? e, string template, params object?[] args)
    {
        if (_logger == null) throw _loggerNotInit;
        _logger.Warn(e, template, args);
    }

    public void Error(string template, params object?[] args)
    {
        if (_logger == null) throw _loggerNotInit;
        _logger.Error(template, args);
    }

    public void Error(Exception? e, string template, params object?[] args)
    {
        if (_logger == null) throw _loggerNotInit;
        _logger.Error(e, template, args);
    }

    #endregion
}
