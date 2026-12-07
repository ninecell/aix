using MemoryPack;
using ProtoBuf;

namespace SerBench.Formats;

// 版本兼容实验用的"改了字段"的类型（Compat.cs 用）。每种格式两种改法：
//   末尾追加 = V2：在末尾加一个字段 Extra（新版本多一个字段，旧版本没有）
//   中间插入 = V2Mid：在第 3 个字段的位置插入一个字段 Speed，后面的字段顺延
// 共同字段永远是 Id/X/Y/Z/Yaw/Seq 六个，用来判断"解码出来的老字段还对不对"。

// ---------- MemoryPack 默认档 ----------

[MemoryPackable]
public partial class MpMoveV2
{
    public long Id { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float Yaw { get; set; }
    public int Seq { get; set; }
    public int Extra { get; set; }
}

[MemoryPackable]
public partial class MpMoveV2Mid
{
    public long Id { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Speed { get; set; }
    public float Z { get; set; }
    public float Yaw { get; set; }
    public int Seq { get; set; }
}

// ---------- MemoryPack VersionTolerant 档 ----------
// Sequential：按成员声明顺序编号，新字段只能加在末尾
[MemoryPackable(GenerateType.VersionTolerant, SerializeLayout.Sequential)]
public partial class VtMoveV2
{
    public long Id { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float Yaw { get; set; }
    public int Seq { get; set; }
    public int Extra { get; set; }
}

[MemoryPackable(GenerateType.VersionTolerant, SerializeLayout.Sequential)]
public partial class VtMoveV2Mid
{
    public long Id { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Speed { get; set; }
    public float Z { get; set; }
    public float Yaw { get; set; }
    public int Seq { get; set; }
}

// ---------- MemoryPack VersionTolerant + 显式序号档 ----------
// Explicit：每个成员标 MemoryPackOrder，编号与声明位置脱钩（等价于 protobuf 的字段编号）。
// 老类型一开始就得显式编号（0~5 与声明顺序一致时，逐字节和 Sequential 相同），否则以后往中间插字段时位置一变编号就跟着变。

[MemoryPackable(GenerateType.VersionTolerant, SerializeLayout.Explicit)]
public partial class VtMoveExplicit
{
    [MemoryPackOrder(0)] public long Id { get; set; }
    [MemoryPackOrder(1)] public float X { get; set; }
    [MemoryPackOrder(2)] public float Y { get; set; }
    [MemoryPackOrder(3)] public float Z { get; set; }
    [MemoryPackOrder(4)] public float Yaw { get; set; }
    [MemoryPackOrder(5)] public int Seq { get; set; }
}

[MemoryPackable(GenerateType.VersionTolerant, SerializeLayout.Explicit)]
public partial class VtMoveV2Explicit
{
    [MemoryPackOrder(0)] public long Id { get; set; }
    [MemoryPackOrder(1)] public float X { get; set; }
    [MemoryPackOrder(2)] public float Y { get; set; }
    [MemoryPackOrder(3)] public float Z { get; set; }
    [MemoryPackOrder(4)] public float Yaw { get; set; }
    [MemoryPackOrder(5)] public int Seq { get; set; }
    [MemoryPackOrder(6)] public int Extra { get; set; }
}

[MemoryPackable(GenerateType.VersionTolerant, SerializeLayout.Explicit)]
public partial class VtMoveV2MidExplicit
{
    [MemoryPackOrder(0)] public long Id { get; set; }
    [MemoryPackOrder(1)] public float X { get; set; }
    [MemoryPackOrder(2)] public float Y { get; set; }
    [MemoryPackOrder(6)] public float Speed { get; set; }
    [MemoryPackOrder(3)] public float Z { get; set; }
    [MemoryPackOrder(4)] public float Yaw { get; set; }
    [MemoryPackOrder(5)] public int Seq { get; set; }
}

// ---------- protobuf-net（线上格式 = protobuf）----------
// 追加 = 新 tag 7；中间插入 = 声明顺序放在中间但 tag 仍是新编号 7（protobuf 靠 tag 不靠顺序）

[ProtoContract]
public sealed class PbnMoveV2
{
    [ProtoMember(1)] public long Id { get; set; }
    [ProtoMember(2)] public float X { get; set; }
    [ProtoMember(3)] public float Y { get; set; }
    [ProtoMember(4)] public float Z { get; set; }
    [ProtoMember(5)] public float Yaw { get; set; }
    [ProtoMember(6)] public int Seq { get; set; }
    [ProtoMember(7)] public int Extra { get; set; }
}

[ProtoContract]
public sealed class PbnMoveV2Mid
{
    [ProtoMember(1)] public long Id { get; set; }
    [ProtoMember(2)] public float X { get; set; }
    [ProtoMember(3)] public float Y { get; set; }
    [ProtoMember(7)] public float Speed { get; set; }
    [ProtoMember(4)] public float Z { get; set; }
    [ProtoMember(5)] public float Yaw { get; set; }
    [ProtoMember(6)] public int Seq { get; set; }
}
