using Aix.Core.Messaging;
using Aix.Core.Service;
using Aix.Logging;
using Microsoft.Extensions.Logging;
using Proto;

namespace Aix.Core.Runtime;

// service runtime context

public class Context
{
    // 可全局引用的 context 变量
    private static readonly AsyncLocal<Context?> AsyncLocal = new();

    // proto 的 actor context,Call 用它把回调排回本服务的邮箱
    // internal:Proto 类型不进公共 API
    internal readonly IContext ActorContext;

    public readonly Identity Identity;

    public readonly string Kind;

    private readonly ILogger _logger;

    // 最后一条消息回复给了谁
    // 用来防止以下情况：
    // - 被调方法: 使用 Context.Respond()
    // - 方法又返回了非 null 的数据
    // 此时会造成多个返回结果给调用者
    private PID? _lastReplyTo;

    // internal 构造：参数带 proto 类型，不能出现在公共 API(硬性边界 #1)
    internal Context(string kind, Identity identity, IContext actorContext)
    {
        Kind = kind;
        Identity = identity;
        ActorContext = actorContext;
        // logger 的名字决定怎么给这个服务调级别: [logging.level] 配置和 Logger.SetLevel 都是从名字开头起,
        // 按点号一段一段往短了匹配(配 Game.Room 就管得到 Game.Room.room-5)。
        _logger = Logger.Create($"{Kind}.{Identity}");
    }

    // 获取当前服务的上下文对象(可安全的调用)
    public static Context? Current => AsyncLocal.Value;

    // 当前这条请求回过信了吗：拿信封上的请求方对账本
    internal bool Replied => ActorContext.Sender is { } s && s.Equals(_lastReplyTo);

    // 全仓唯一写点:只允许 Runtime 派发调用
    internal static void Set(Context? c)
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
        var messageType = ActorContext.Message?.GetType().Name;
        Error(e, "call failed: {MessageType} {Reason}", messageType, e.Message);
        if (e is CallException call)
            // 调别的服务失败: 错误码和原因原样往上传。
            // 带上异常记 Warn, 堆栈里能看到是哪一行发起的调用; 对方处理时出错的完整堆栈, 对方自己已经记过
            error = new Error { Code = call.Code, Message = call.Message };
        else
            error = new Error
            {
                Code = CallException.Internal,
                Message = $"{Kind}:{Identity}: {e.Message}"
            };

        // 有人在等回信才回。Message.Call 的回调出错时, 那条消息可能早就回过了, 这里会再回一次:
        // 多出来的那次会被 proto 丢掉, 不会送到别的请求方
        if (ActorContext.Sender is not null) Respond(error);
    }

    // 将处理结果返回给调用者
    // ReSharper disable once MemberCanBePrivate.Global
    public void Respond(Response response)
    {
        var sender = ActorContext.Sender;
        if (sender is null) throw new Exception("cannot respond result to 'Send()' call.");

        var messageType = response.GetType().Name ?? "";
        if (sender.Equals(_lastReplyTo))
        {
            _logger.Error($"duplicated reply to '{_lastReplyTo}', message:{messageType}");
            return;
        }

        _lastReplyTo = sender;
        ActorContext.Respond(response);
    }

    #region log methods

    public void Debug(string template, params object?[] args)
    {
        if (_logger == null) throw new Exception("logger not initialized");
        _logger.Debug(template, args);
    }

    public void Debug(Exception? e, string template, params object?[] args)
    {
        if (_logger == null) throw new Exception("logger not initialized");
        _logger.Debug(e, template, args);
    }

    public void Info(string template, params object?[] args)
    {
        if (_logger == null) throw new Exception("logger not initialized");
        _logger.Info(template, args);
    }

    public void Info(Exception? e, string template, params object?[] args)
    {
        if (_logger == null) throw new Exception("logger not initialized");
        _logger.Info(e, template, args);
    }

    public void Warn(string template, params object?[] args)
    {
        if (_logger == null) throw new Exception("logger not initialized");
        _logger.Warn(template, args);
    }

    public void Warn(Exception? e, string template, params object?[] args)
    {
        if (_logger == null) throw new Exception("logger not initialized");
        _logger.Warn(e, template, args);
    }

    public void Error(string template, params object?[] args)
    {
        if (_logger == null) throw new Exception("logger not initialized");
        _logger.Error(template, args);
    }

    public void Error(Exception? e, string template, params object?[] args)
    {
        if (_logger == null) throw new Exception("logger not initialized");
        _logger.Error(e, template, args);
    }

    #endregion
}
