using System.Buffers.Binary;
using Aix.Core;
using Aix.Service;
using Aix.Service.Messaging;

namespace Sample;

// 请求给计数器增加指定数值，并返回新的总数。
public sealed class Add(int delta) : Request<Total>
{
    // 本次请求指定的增量。
    public int Delta { get; } = delta;
}

// 向请求方报告计数器处理 Add 请求后的总数。
public sealed class Total(int value) : Response(true)
{
    // 处理本次请求后的累计值。
    public int Value { get; } = value;
}

// 为两个独立加载的服务编解码增量请求和总数响应。
// 说明：两端各自加载消息类和编解码器，按消息编号和小端整数格式交换数据。
public abstract class Endpoint : Service, IMessageCodec
{
    // 把增量请求或总数响应编码为消息编号和四个字节。
    // 说明：第二版在总数为 -1 时模拟响应解码失败，以检验计数结果是否仍保留。
    public (int Id, byte[] Bytes) Encode(IMessage message)
    {
        var (id, value) = message switch
        {
            Add add => (101, add.Delta),
#if V2
            Total { Value: -1 } => (103, -1), // 故意选用 Decode 不支持的编号
#endif
            Total total => (102, total.Value),
            _ => throw new InvalidDataException("Unknown message")
        };
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        return (id, bytes);
    }

    // 按约定的编号和长度还原本地消息，对未知编号或错误长度报告失败。
    public IMessage Decode(int id, ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 4) throw new InvalidDataException("Invalid length");
        var value = BinaryPrimitives.ReadInt32LittleEndian(bytes);
        return id switch
        {
            101 => new Add(value),
            102 => new Total(value),
            _ => throw new InvalidDataException("Unknown message id")
        };
    }
}

// 提供两种计数规则，用结果判断排队请求实际由哪个版本处理。
[ServiceDescriptorAttribute("sample.counter")]
public sealed class Counter : Endpoint
{
    // 保存跨版本延续的计数值。
    [Stateful(Id = 1)] private int _value;

#if V2
    // 按两倍增量累加，让新版的处理结果与旧版可区分。
    public Task<Total> Double(Add request) => Task.FromResult(new Total(_value += request.Delta * 2));
#else
    // 按原始增量累加，作为更新前的对照。
    public Task<Total> Increment(Add request) => Task.FromResult(new Total(_value += request.Delta));
#endif
}

// 从独立的加载环境向计数器发送请求，检验两端能否使用各自的消息类型。
[ServiceDescriptorAttribute("sample.caller")]
public sealed class Caller : Endpoint
{
    // 指向计数器的引用，更新前后保持不变。
    private IServiceReference? _counter;
    // 在请求发出后通知测试，便于控制提交更新的时机。
    private TaskCompletionSource? _queued;

    // 接收计数器引用和用于通知请求已发出的信号。
    public override Task<InitResponse> Init(InitRequest req)
    {
        _counter = (IServiceReference?)req.Args[0];
        _queued = (TaskCompletionSource?)req.Args[1];
        return base.Init(req);
    }

    // 将管理命令转换为本地增量请求，再把总数以文本返回。
    // 说明：传入第二个参数时，在等待响应之前发出通知，使测试可以在请求尚未完成时提交更新。
    public async Task<AdminResponse> Run(AdminRequest request)
    {
        var target = _counter ?? throw new InvalidOperationException("Missing target");
        var task = target.Request(new Add(int.Parse(request.Args[0])), null);
        if (request.Args.Length > 1) _queued?.TrySetResult();
        var total = await task ?? throw new InvalidDataException("Missing result");
        return new AdminResponse(true) { Output = total.Value.ToString() };
    }
}
