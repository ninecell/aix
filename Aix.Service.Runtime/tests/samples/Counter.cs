using System.Buffers.Binary;
using Aix.Core;
using Aix.Service;
using Aix.Service.Messaging;

namespace Sample;

public sealed class Add(int delta) : Request<Total>
{
    public int Delta { get; } = delta;
}

public sealed class Total(int value) : Response(true)
{
    public int Value { get; } = value;
}

// 两端只有编号和小端整数格式相同，具体消息类和编解码器随服务独立装载。
public abstract class Endpoint : Service, IMessageCodec
{
    public (int Id, byte[] Bytes) Encode(IMessage message)
    {
        var (id, value) = message switch
        {
            Add add => (101, add.Delta),
#if V2
            Total { Value: -1 } => (103, -1), // 旧调用方不认识的回信编号
#endif
            Total total => (102, total.Value),
            _ => throw new InvalidDataException("Unknown message")
        };
        var bytes = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, value);
        return (id, bytes);
    }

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

[ServiceDescriptorAttribute("sample.counter")]
public sealed class Counter : Endpoint
{
    [Stateful(Id = 1)] private int _value;

#if V2
    public Task<Total> Double(Add request) => Task.FromResult(new Total(_value += request.Delta * 2));
#else
    public Task<Total> Increment(Add request) => Task.FromResult(new Total(_value += request.Delta));
#endif
}

[ServiceDescriptorAttribute("sample.caller")]
public sealed class Caller : Endpoint
{
    private IServiceReference? _counter;
    private TaskCompletionSource? _queued;

    public override Task<InitResponse> Init(InitRequest req)
    {
        _counter = (IServiceReference?)req.Args[0];
        _queued = (TaskCompletionSource?)req.Args[1];
        return base.Init(req);
    }

    // 管理请求仅用来触发调用，业务请求和回复都必须在这里使用本地类型。
    public async Task<AdminResponse> Run(AdminRequest request)
    {
        var target = _counter ?? throw new InvalidOperationException("Missing target");
        var task = target.Request(new Add(int.Parse(request.Args[0])), null);
        if (request.Args.Length > 1) _queued?.TrySetResult();
        var total = await task ?? throw new InvalidDataException("Missing result");
        return new AdminResponse(true) { Output = total.Value.ToString() };
    }
}
