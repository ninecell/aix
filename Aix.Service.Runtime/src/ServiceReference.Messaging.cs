using System.Runtime.Loader;
using Aix.Core;
using Aix.Service.Messaging;
using Proto;

namespace Aix.Service.Runtime;

internal sealed partial class ServiceReference
{
    // 默认超时。TODO: 后续从配置读
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    // 计时器能接受的最长时间(约 49.7 天); 再长, proto 新建计时器时会抛参数越界
    private static readonly TimeSpan MaxTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    // 把 proto 返回的原始结果变成 Task<T>: 要么是 T, 要么带着 CallException。
    // 没拿到结果的四种情况统一成 CallException, 调用方只需要认这一种异常。
    private async Task<T> Unwrap<T>(Task<MessageEnvelope> raw, IMessageCodec? codec) where T : IResponse
    {
        object? msg;
        try
        {
            msg = MessageEnvelope.UnwrapMessage(await raw);
        }
        catch (TimeoutException e)
        {
            throw new CallException(CallException.Timeout, $"{this}: no reply in time", e);
        }
        catch (DeadLetterException e)
        {
            throw new CallException(CallException.Unavailable, $"{this}: target unavailable", e);
        }

        if (codec is not null && msg is not Error)
        {
            if (msg is not EncodedResponse encoded)
                throw new CallException(CallException.BadReply, $"{this}: expected an encoded reply");
            try { msg = codec.Decode(encoded.Id, encoded.Bytes); }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                throw new CallException(CallException.BadReply, $"{this}: invalid reply {encoded.Id}", e);
            }
        }

        return msg switch
        {
            Error e => throw new CallException(e.Code, e.Message),
            T resp => resp,
            _ => throw new CallException(CallException.BadReply,
                $"{this}: unexpected reply {msg?.GetType().Name ?? "null"}")
        };
    }

    // 超时翻译成 proto 的两种调用: Timeout.InfiniteTimeSpan 不挂计时器、一直等; 其余到点抛 TimeoutException。
    // internal: 测试直接调它
    internal static Task<MessageEnvelope> RequestRaw(ISenderContext sender, PID pid, IRequest req, TimeSpan timeout)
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

    public void Send(IRequest request)
    {
        System.Root.Send(Pid, Encode(request, out _));
    }

    private static IRequest Encode(IRequest request, out IMessageCodec? codec)
    {
        codec = null;
        // 框架自身也可能在可回收的共享环境中运行，不能靠 IsCollectible 判定 HTTP 等框架请求。
        var source = AssemblyLoadContext.GetLoadContext(request.GetType().Assembly);
        if (source == AssemblyLoadContext.Default || source == AssemblyLoadContext.GetLoadContext(typeof(Service).Assembly)
            || source == AssemblyLoadContext.GetLoadContext(typeof(ServiceReference).Assembly))
            return request;

        if (ServiceContext.Current is not ServiceContext { ActorContext.Actor: ServiceActor { Codec: { } local } })
            throw new InvalidOperationException("Private requests require a service codec");
        codec = local;
        var (id, bytes) = codec.Encode(request);
        return request is IPriorityRequest ? new PriorityEncodedRequest(id, bytes) : new EncodedRequest(id, bytes);
    }

    // 同步消息调用，使用 callback 来处理返回结果。
    // Call() 下方的代码会立刻执行。
    internal void Call<T>(Request<T> req, Callback<T> callback, TimeSpan? timeout = null)
        where T : Response
    {
        // Call 只能在服务内发起:ReenterAfter 只在 actor 的 IContext 上有,回调必须排回本服务的邮箱
        var caller = ServiceContext.Current as ServiceContext ?? throw new Exception(
            """
            Call can only be used inside a service:
            its callback runs in the calling service's mailbox.
            Outside a service, use Request instead.
            """
        );
        var actorContext = caller.ActorContext;

        var task = RequestRaw(actorContext, Pid, Encode(req, out var codec), timeout ?? DefaultTimeout);

        // Proto 自己处理 Continuation，不经过 ReceiveAsync，回调期间须恢复当前服务。
        actorContext.ReenterAfter(task, async raw =>
        {
            ServiceContext.Set(caller);
            try
            {
                // 原样 Task<T> 交给回调:成功=T,失败=带着异常,由回调自己处理
                await callback(Unwrap<T>(raw, codec));
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // 回调里没接住的异常, 和处理消息时出错一样处理: 记日志、给原请求方回 Error, 服务接着处理下一条。
                // 回调执行时, proto 已经把 actor 当前的消息换回了发起 Call 的那条, 所以 Error 会回给那条消息的请求方。
                // OutOfMemoryException 不接: 交给 proto, 它会直接结束进程
                caller.Fail(e);
            }
            finally
            {
                // 清空 context，避免残留的 context 会影响下一次 Call 的调用
                ServiceContext.Set(null);
            }
        });
    }

    // 异步调用目标服务
    // 调用者必须使用 await，否则结果丢弃、超时/不可达/错误响应全变成无人观察的异常，默认静默吞掉，出问题时连一行日志都没有
    // 但要注意：await 会阻塞本 actor 后续的消息，直到本次调用的结果返回或超时
    public async Task<T?> Request<T>(IRequest<T> request, TimeSpan? timeout) where T : IResponse
    {
        // 自调用护栏:await 期间本服务邮箱停摆,回信永远进不来,只能白等到超时
        if (ServiceContext.Current is ServiceContext c && c.ActorContext.Self.Equals(Pid))
            throw new InvalidOperationException(
                "A service cannot Request itself: while it waits, its mailbox is paused, so the reply can never arrive. Use Call instead.");

        var task = RequestRaw(System.Root, Pid, Encode(request, out var codec), timeout ?? DefaultTimeout);
        return await Unwrap<T>(task, codec);
    }
}

internal record EncodedRequest(int Id, byte[] Bytes) : IRequest;
internal sealed record PriorityEncodedRequest(int Id, byte[] Bytes) : EncodedRequest(Id, Bytes), IPriorityRequest;
internal sealed record EncodedResponse(int Id, byte[] Bytes) : IResponse;
