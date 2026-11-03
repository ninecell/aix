using Aix.Core.Runtime;
using Proto;

namespace Aix.Core.Messaging;

public abstract class Message
{
    // 默认超时。TODO: 后续从配置读
    private static readonly Timeout DefaultTimeout = Timeout.FiveSeconds;

    // 把 proto 返回的原始结果变成 Task<T>:要么是 T,要么带着异常
    private async Task<T> Unwrap<T>(Task<MessageEnvelope> raw) where T : Response
    {
        // 超时、目标不存在的异常从这里抛出
        var msg = MessageEnvelope.UnwrapMessage(await raw);
        return msg switch
        {
            T r => r,
            Error e => throw new Exception(e.Message),
            _ => throw new Exception($"Response type not match: {msg?.GetType().Name ?? "null"}")
        };
    }

    // Timeout 翻译成 proto 的两次调用:Infinite 走无超时重载(不挂计时器,一直等),
    // 有限值换算成 TimeSpan 走带超时重载(到点抛 TimeoutException)
    private static Task<MessageEnvelope> RequestRaw(ISenderContext sender, PID pid, Request req, Timeout timeout)
    {
        // 有限值必须是正数:0 会变成"立即超时",其他负数会让 proto 深处抛参数越界,
        // 都在门口拦下, 报个看得懂的错
        if (timeout != Timeout.Infinite && timeout.Mill <= 0)
            throw new ArgumentException($"invalid timeout: {timeout.Mill}ms, must be positive or Timeout.Infinite");

        return timeout == Timeout.Infinite
            ? sender.RequestAsync<MessageEnvelope>(pid, req)
            : sender.RequestAsync<MessageEnvelope>(pid, req, TimeSpan.FromMilliseconds(timeout.Mill));
    }

    protected void Send(PID pid, Request req)
    {
        Services.System.Root.Send(pid, req);
    }

    protected void Call<T>(PID pid, Request<T> req, Callback<T> callback, Timeout? timeout = null)
        where T : Response
    {
        // Call 只能在服务内发起:ReenterAfter 只在 actor 的 IContext 上有,回调必须排回本服务的邮箱
        var caller = Context.Current
                     ?? throw new InvalidOperationException(
                         "ReenterCall can only be called inside a service. Please use 'AsyncCall' instead.");
        var actor = caller.ActorContext;

        var task = RequestRaw(actor, pid, req, timeout ?? DefaultTimeout);

        // 回调与 Context.Current,整个说明都在这里:
        //
        // 1. Call 发出请求后马上返回;回调要等回信到了才执行。
        // 2. 回信到了,proto 把回调包进一条叫 Continuation 的系统消息,丢回本服务邮箱排队,轮到它才执行。
        // 3. 在我们框架中,Context.Current 平时是在 Runtime.ReceiveAsync() 里设置的:
        //    凡是会交给 Runtime 处理的消息(业务消息,以及 Started 这类生命周期消息),
        //    在开头设置一次,处理这条消息的代码读到的都是这个值。
        // 4. Continuation 是例外:proto 自己消化这种消息,不交给 Runtime,
        //    没人设置,回调里读到的 Context.Current 是空的。
        // 5. 所以回调第一行自己把 caller 放回去,回调里的代码(比如再调一次 Call)
        //    才知道"我是谁";跑完清掉。
        actor.ReenterAfter(task, async raw =>
        {
            Context.Set(caller);
            try
            {
                // 原样 Task<T> 交给回调:成功=T,失败=带着异常,由回调自己处理
                await callback(Unwrap<T>(raw));
            }
            catch (Exception)
            {
                // 回调自己没接住的异常不能冒到监督那里(否则服务会被重启),先吞掉
                // TODO 接入日志后在这里记下异常
            }
            finally
            {
                Context.Set(null);
            }
        });
    }

    protected async Task<T> AsyncCall<T>(PID pid, Request<T> req, Timeout? timeout = null) where T : Response
    {
        // 自调用护栏:await 期间本服务邮箱停摆,回信永远进不来,只能白等到超时
        if (Context.Current is { } c && c.ActorContext.Self.Equals(pid))
            throw new InvalidOperationException("服务不能 AsyncCall 自己:等待期间邮箱停摆,回信永远到不了,请改用 Call");

        var task = RequestRaw(Services.System.Root, pid, req, timeout ?? DefaultTimeout);
        return await Unwrap<T>(task);
    }
}
