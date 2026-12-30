using System.Runtime.Loader;
using Aix.Core;
using Aix.Service.Messaging;
using Proto;

namespace Aix.Service.Runtime;

internal sealed partial class ServiceReference
{
    // 未指定超时时间时等待响应的时长。
    // TODO: 后续从配置读
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    // 请求计时器支持的最长等待时间，约为 49.7 天。
    private static readonly TimeSpan MaxTimeout = TimeSpan.FromMilliseconds(uint.MaxValue - 1);

    // 取得请求声明的响应，必要时使用发起请求时的编解码器还原消息。
    // 说明：等待超时、目标不可用、错误响应和无效响应都会转换为 CallException。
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

    // 按指定的等待时限发送请求，返回尚未解码的响应。
    // 注意：有限时长须在 1 毫秒到约 49.7 天之间，Timeout.InfiniteTimeSpan 表示一直等待。
    internal static Task<MessageEnvelope> RequestRaw(ISenderContext sender, PID pid, IRequest req, TimeSpan timeout)
    {
        // 省略超时参数会使用系统默认时限。传入 CancellationToken.None 才不会启动超时计时器。
        if (timeout == Timeout.InfiniteTimeSpan)
            return sender.RequestAsync<MessageEnvelope>(pid, req, CancellationToken.None);

        // 过短的时限可能被截断为零，过长的时限会超过计时器范围。
        if (timeout < TimeSpan.FromMilliseconds(1) || timeout > MaxTimeout)
            throw new ArgumentOutOfRangeException(nameof(timeout), timeout,
                "Timeout must be between 1 ms and about 49.7 days, or Timeout.InfiniteTimeSpan to wait without a limit.");

        return sender.RequestAsync<MessageEnvelope>(pid, req, timeout);
    }

    // 向服务发送请求，不等待响应。
    public void Send(IRequest request)
    {
        System.Root.Send(Pid, Encode(request, out _));
    }

    // 返回可直接投递的请求，并通过 codec 提供解码响应所需的编解码器。
    // 说明：请求类型来自默认加载上下文或 Service、ServiceReference 所在上下文时，原样发送且 codec 为 null。
    // 注意：其他请求须由发起服务的编解码器编码，编码后仍保留原请求的优先级。
    private static IRequest Encode(IRequest request, out IMessageCodec? codec)
    {
        codec = null;
        // 共享的框架程序集也可能被回收，不能仅凭 IsCollectible 判断是否需要编码。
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

    // 发起异步请求，完成后在调用服务的邮箱中执行回调。
    // 注意：只能在服务内调用。此方法不等待响应，当前消息处理结束后服务可以继续处理其他消息。
    internal void Call<T>(Request<T> req, Callback<T> callback, TimeSpan? timeout = null)
        where T : Response
    {
        // 回调必须在发起请求的 Actor 中执行，因此不能从服务外部调用。
        var caller = ServiceContext.Current as ServiceContext ?? throw new Exception(
            """
            Call can only be used inside a service:
            its callback runs in the calling service's mailbox.
            Outside a service, use Request instead.
            """
        );
        var actorContext = caller.ActorContext;

        var task = RequestRaw(actorContext, Pid, Encode(req, out var codec), timeout ?? DefaultTimeout);

        // 回调不经过 ReceiveAsync，需要单独恢复发起调用时的服务上下文。
        actorContext.ReenterAfter(task, async raw =>
        {
            ServiceContext.Set(caller);
            try
            {
                // 把任务交给回调，由回调决定如何处理调用失败。
                await callback(Unwrap<T>(raw, codec));
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                // 执行回调时已恢复发起调用的消息，未处理的异常应报告给原请求方。
                // 注意：内存不足异常交由 Actor 系统处理。
                caller.Fail(e);
            }
            finally
            {
                ServiceContext.Set(null);
            }
        });
    }

    // 向目标服务发送请求并等待指定类型的响应。
    // 注意：等待响应期间，本服务不能处理后续消息，因此不能向自己发起此类请求。
    // 说明：timeout 为 null 时采用默认时限，Timeout.InfiniteTimeSpan 表示不限时。
    public async Task<T?> Request<T>(IRequest<T> request, TimeSpan? timeout) where T : IResponse
    {
        // 等待自身回复会阻止邮箱取出刚发出的请求，因此禁止向自己发起这种调用。
        if (ServiceContext.Current is ServiceContext c && c.ActorContext.Self.Equals(Pid))
            throw new InvalidOperationException(
                "A service cannot Request itself: while it waits, its mailbox is paused, so the reply can never arrive. Use Call instead.");

        var task = RequestRaw(System.Root, Pid, Encode(request, out var codec), timeout ?? DefaultTimeout);
        return await Unwrap<T>(task, codec);
    }
}

// 保存请求的消息编号和字节数据，避免要求两个服务共享同一个请求类型。
internal record EncodedRequest(int Id, byte[] Bytes) : IRequest;
// 让已编码的优先请求仍按优先消息排队。
internal sealed record PriorityEncodedRequest(int Id, byte[] Bytes) : EncodedRequest(Id, Bytes), IPriorityRequest;
// 保存响应的消息编号和字节数据，供请求方还原为本地响应类型。
internal sealed record EncodedResponse(int Id, byte[] Bytes) : IResponse;
