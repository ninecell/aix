using BenchmarkDotNet.Attributes;
using SerBench;

namespace SerBench.Bench;

// 一个消息形状一个类；ParamsSource 给出这个形状下所有进速度基准的编解码器。
// Encode/Decode = 普通写法（每次新 byte[] / 新对象）；EncodeReuse/DecodeReuse = 复用写法（预分配缓冲 / 覆写旧对象）。
// 分配量诊断统一在 BenchConfig 里挂（MemoryDiagnoser.Default），类上不重复标。

public class MoveBench
{
    [ParamsSource(typeof(Registry), nameof(Registry.MoveBench))]
    public ICodec Codec { get; set; } = null!;

    [Benchmark] public void Encode() => Codec.Encode();
    [Benchmark] public void Decode() => Codec.Decode();
    [Benchmark] public void EncodeReuse() => Codec.EncodeReuse();
    [Benchmark] public void DecodeReuse() => Codec.DecodeReuse();
}

public class AoiBench
{
    [ParamsSource(typeof(Registry), nameof(Registry.AoiBench))]
    public ICodec Codec { get; set; } = null!;

    [Benchmark] public void Encode() => Codec.Encode();
    [Benchmark] public void Decode() => Codec.Decode();
    [Benchmark] public void EncodeReuse() => Codec.EncodeReuse();
    [Benchmark] public void DecodeReuse() => Codec.DecodeReuse();
}

public class ChatBench
{
    [ParamsSource(typeof(Registry), nameof(Registry.ChatBench))]
    public ICodec Codec { get; set; } = null!;

    [Benchmark] public void Encode() => Codec.Encode();
    [Benchmark] public void Decode() => Codec.Decode();
    [Benchmark] public void EncodeReuse() => Codec.EncodeReuse();
    [Benchmark] public void DecodeReuse() => Codec.DecodeReuse();
}

public class BagBench
{
    [ParamsSource(typeof(Registry), nameof(Registry.BagBench))]
    public ICodec Codec { get; set; } = null!;

    [Benchmark] public void Encode() => Codec.Encode();
    [Benchmark] public void Decode() => Codec.Decode();
    [Benchmark] public void EncodeReuse() => Codec.EncodeReuse();
    [Benchmark] public void DecodeReuse() => Codec.DecodeReuse();
}

public class RankBench
{
    [ParamsSource(typeof(Registry), nameof(Registry.RankBench))]
    public ICodec Codec { get; set; } = null!;

    [Benchmark] public void Encode() => Codec.Encode();
    [Benchmark] public void Decode() => Codec.Decode();
    [Benchmark] public void EncodeReuse() => Codec.EncodeReuse();
    [Benchmark] public void DecodeReuse() => Codec.DecodeReuse();
}

public class MapBench
{
    [ParamsSource(typeof(Registry), nameof(Registry.MapBench))]
    public ICodec Codec { get; set; } = null!;

    [Benchmark] public void Encode() => Codec.Encode();
    [Benchmark] public void Decode() => Codec.Decode();
    [Benchmark] public void EncodeReuse() => Codec.EncodeReuse();
    [Benchmark] public void DecodeReuse() => Codec.DecodeReuse();
}
