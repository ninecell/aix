using System.Runtime.CompilerServices;

namespace SerBench;

public interface ICodec
{
    string Format { get; }
    string Variant { get; }
    string Shape { get; }
    string Name { get; }
    string Key { get; }
    /// <summary>样本消息编码后的字节数（不含用户自定义包头）。</summary>
    int Size { get; }
    /// <summary>false = 只进体积表，不进速度基准（定点整数变体与 double 变体速度同量级，省时间）。</summary>
    bool Speed { get; }
    /// <summary>样本编码后的字节数组副本（稳定性测试拿它当变异的底本）。</summary>
    byte[] SampleBytes { get; }

    /// <summary>把样本编码、解码各走一遍，结果与样本不符就抛异常。基准开跑前的保险丝。</summary>
    void Init();

    // ---- 普通写法：每次调用产出新的 byte[] / 新对象 ----
    void Encode();
    void Decode();

    // ---- 复用写法：写进预分配缓冲 / 覆写旧对象 ----
    void EncodeReuse();
    void DecodeReuse();

    // ---- 给稳定性测试用的非泛型入口。解码器返回 null 时原样返回 null（有的库把某些坏字节解成 null 而不抛异常）----
    object? DecodeObject(byte[] data);
    bool IsSample(object o);
}

public abstract class Codec<T> : ICodec where T : class, new()
{
    public static volatile int Sink;

    protected T Value = null!;
    protected T Target = null!;
    protected byte[] Payload = null!;
    protected byte[] Out = null!;

    public string Format { get; }
    public string Variant { get; }
    public string Shape { get; }
    public int Size => Payload.Length;
    public bool Speed { get; init; } = true;
    public string Name => Variant.Length == 0 ? Format : $"{Format}/{Variant}";
    public string Key => $"{Shape}:{Name}";

    protected Codec(string format, string variant, string shape)
    {
        Format = format;
        Variant = variant;
        Shape = shape;
    }

    protected abstract T BuildSample();
    protected abstract bool MatchesSample(T o);

    public abstract byte[] Encode(T v);
    public abstract T? Decode(byte[] data);
    /// <summary>写进内部复用缓冲，返回字节数。</summary>
    public abstract int EncodeReuse(T v);
    /// <summary>最近一次 <see cref="EncodeReuse"/> 写出的字节（复用缓冲的只读视图，下一次调用前有效）。</summary>
    public abstract ReadOnlySpan<byte> ReuseEncoded { get; }
    public abstract void DecodeInto(byte[] data, T target);

    public void Init()
    {
        Value = BuildSample();
        Payload = Encode(Value);
        Target = new T();
        // 复用缓冲留一倍余量，保证"复用写法"测的是稳态而不是首次扩容
        Out = new byte[Payload.Length * 2 + 4096];

        VerifyRoundTrip();
    }

    private void VerifyRoundTrip()
    {
        if (!MatchesSample(Decode(Payload)!))
            throw new InvalidOperationException($"{Key}: plain round trip does not match the sample");

        // 覆写两次 + 逐字节比：复用写法有状态（Clear / Seek），只调一次、只比长度都发现不了"第二次开始写坏"
        RequireReuseEncodeMatches(1);
        RequireReuseEncodeMatches(2);

        // 覆写两次：合并语义若是"追加"（集合越合越长），第二次才会暴露
        DecodeInto(Payload, Target);
        DecodeInto(Payload, Target);
        if (!MatchesSample(Target))
            throw new InvalidOperationException($"{Key}: reuse decode does not overwrite (second decode does not match the sample)");
    }

    private void RequireReuseEncodeMatches(int call)
    {
        if (EncodeReuse(Value) != Payload.Length || !ReuseEncoded.SequenceEqual(Payload))
            throw new InvalidOperationException($"{Key}: reuse encode differs from plain encode (call {call})");
    }

    public byte[] SampleBytes => (byte[])Payload.Clone();

    // 基准动作里不做逐字段比对：Aoi/Bag 这种大形状的比对开销（LINQ + 装箱）会淹没解码本身。
    // 正确性只在 Init() 里验一次；这里用 RuntimeHelpers.GetHashCode 非虚调用"用一下"结果对象，各库代价一致。
    public void Encode() => Sink = Encode(Value).Length;
    public void Decode() => Sink = RuntimeHelpers.GetHashCode(Decode(Payload));
    public void EncodeReuse() => Sink = EncodeReuse(Value);
    public void DecodeReuse()
    {
        DecodeInto(Payload, Target);
        Sink = RuntimeHelpers.GetHashCode(Target);
    }

    public object? DecodeObject(byte[] data) => Decode(data);
    public bool IsSample(object o) => o is T t && MatchesSample(t);

    public override string ToString() => Name;
}
