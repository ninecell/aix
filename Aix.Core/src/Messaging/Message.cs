using Aix.Core.Runtime;
using Proto;

namespace Aix.Core.Messaging;

public abstract class Message
{
    // 默认超时。TODO: 后续从配置读
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    // 计时器能接受的最长时间(约 49.7 天); 再长, proto 新建计时器时会抛参数越界
    internal static readonly TimeSpan MaxTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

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

    // 超时翻译成 proto 的两种调用: Timeout.InfiniteTimeSpan 不挂计时器、一直等; 其余到点抛 TimeoutException。
    // internal: 测试直接调它
    internal static Task<MessageEnvelope> RequestRaw(ISenderContext sender, PID pid, Request req, TimeSpan timeout)
    {
        // 注意: proto 那个不带超时参数的 RequestAsync 并不是不限时, 它用 ActorSystem 配置里的默认请求超时(默认 5 秒)。
        // 要一直等, 得走带 CancellationToken 的重载、传 None: 不挂计时器, 回信不来就一直等
        if (timeout == Timeout.InfiniteTimeSpan)
            return sender.RequestAsync<MessageEnvelope>(pid, req, CancellationToken.None);

        // 有限值只能在 1 毫秒到约 49.7 天之间: 不到 1 毫秒(含负数)和太长的值, 到了 proto 里
        // 要么抛参数越界, 要么变成立即超时或永不超时, 都在门口拦下, 报个看得懂的错
        if (timeout < TimeSpan.FromMilliseconds(1) || timeout > MaxTimeout)
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout,
                "Timeout must be between 1 ms and about 49.7 days, or Timeout.InfiniteTimeSpan to wait without a limit.");

        return sender.RequestAsync<MessageEnvelope>(pid, req, timeout);
    }

    protected void Send(PID pid, Request req)
    {
        Services.System.Root.Send(pid, req);
    }

    protected void Call<T>(PID pid, Request<T> req, Callback<T> callback, TimeSpan? timeout = null)
        where T : Response
    {
        // Call 只能在服务内发起:ReenterAfter 只在 actor 的 IContext 上有,回调必须排回本服务的邮箱
        var caller = Context.Current
                     ?? throw new InvalidOperationException(
                         "Call can only be used inside a service: its callback runs in the calling service's mailbox. " +
                         "Outside a service, use Request instead.");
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

    protected async Task<T> AsyncCall<T>(PID pid, Request<T> req, TimeSpan? timeout = null) where T : Response
    {
        // 自调用护栏:await 期间本服务邮箱停摆,回信永远进不来,只能白等到超时
        if (Context.Current is { } c && c.ActorContext.Self.Equals(pid))
            throw new InvalidOperationException(
                "A service cannot Request itself: while it waits, its mailbox is paused, so the reply can never arrive. Use Call instead.");

        var task = RequestRaw(Services.System.Root, pid, req, timeout ?? DefaultTimeout);
        return await Unwrap<T>(task);
    }
}
