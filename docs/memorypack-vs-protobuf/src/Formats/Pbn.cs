using ProtoBuf;

namespace SerBench.Formats;

// protobuf-net：特性标注、无 .proto。线上字节格式与 Google.Protobuf 相同，比的是实现。
// 集合成员统一用数组（与 Google.Protobuf 生成代码的 repeated 字段、sproto 的 List 对应）。
// 注意 Deserialize(data, existing) 的合并对集合是追加语义，数组也不例外：覆写路径要先清空（见 PbnCodec.DecodeInto）。

[ProtoContract]
public sealed class PbnMove
{
    [ProtoMember(1)] public long Id { get; set; }
    [ProtoMember(2)] public float X { get; set; }
    [ProtoMember(3)] public float Y { get; set; }
    [ProtoMember(4)] public float Z { get; set; }
    [ProtoMember(5)] public float Yaw { get; set; }
    [ProtoMember(6)] public int Seq { get; set; }
}

[ProtoContract]
public sealed class PbnEntity
{
    [ProtoMember(1)] public long Id { get; set; }
    [ProtoMember(2)] public int Type { get; set; }
    [ProtoMember(3)] public float X { get; set; }
    [ProtoMember(4)] public float Y { get; set; }
    [ProtoMember(5)] public float Z { get; set; }
    [ProtoMember(6)] public int Hp { get; set; }
}

[ProtoContract]
public sealed class PbnAoi
{
    [ProtoMember(1)] public PbnEntity[] Entities { get; set; } = [];
}

[ProtoContract]
public sealed class PbnChat
{
    [ProtoMember(1)] public long Uid { get; set; }
    [ProtoMember(2)] public string Name { get; set; } = "";
    [ProtoMember(3)] public string Text { get; set; } = "";
    [ProtoMember(4)] public long Time { get; set; }
    [ProtoMember(5)] public int Channel { get; set; }
}

[ProtoContract]
public sealed class PbnItem
{
    [ProtoMember(1)] public long Uid { get; set; }
    [ProtoMember(2)] public int CfgId { get; set; }
    [ProtoMember(3)] public int Count { get; set; }
    [ProtoMember(4)] public int Level { get; set; }
    [ProtoMember(5)] public int Quality { get; set; }
}

[ProtoContract]
public sealed class PbnBag
{
    [ProtoMember(1)] public PbnItem[] Items { get; set; } = [];
}

[ProtoContract]
public sealed class PbnRankEntry
{
    [ProtoMember(1)] public int Rank { get; set; }
    [ProtoMember(2)] public string Name { get; set; } = "";
    [ProtoMember(3)] public long Score { get; set; }
    [ProtoMember(4)] public int Avatar { get; set; }
}

[ProtoContract]
public sealed class PbnRank
{
    [ProtoMember(1)] public PbnRankEntry[] Entries { get; set; } = [];
}

[ProtoContract]
public sealed class PbnMap
{
    // IsPacked=true：proto3 对 repeated 标量默认 packed，显式标出来避免默认值歧义
    [ProtoMember(1, IsPacked = true)] public int[] Tiles { get; set; } = [];
}
