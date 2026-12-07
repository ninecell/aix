using System.Runtime.InteropServices;
using MemoryPack;

namespace SerBench.Formats;

// MemoryPack 两种生成模式各定义一套类型（GenerateType 是类型级属性，没法共用）。
// 成员全用 { get; set; } + 无参构造：只有这种形状才支持"覆写旧对象"解码，复用写法才测得起来。

// ---------- 默认档（GenerateType.Object） ----------

[MemoryPackable]
public partial class MpMove
{
    public long Id { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float Yaw { get; set; }
    public int Seq { get; set; }
}

[MemoryPackable]
public partial class MpEntity
{
    public long Id { get; set; }
    public int Type { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public int Hp { get; set; }
}

[MemoryPackable]
public partial class MpAoi
{
    public MpEntity[] Entities { get; set; } = [];
}

[MemoryPackable]
public partial class MpChat
{
    public long Uid { get; set; }
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public long Time { get; set; }
    public int Channel { get; set; }
}

[MemoryPackable]
public partial class MpItem
{
    public long Uid { get; set; }
    public int CfgId { get; set; }
    public int Count { get; set; }
    public int Level { get; set; }
    public int Quality { get; set; }
}

[MemoryPackable]
public partial class MpBag
{
    public MpItem[] Items { get; set; } = [];
}

[MemoryPackable]
public partial class MpRankEntry
{
    public int Rank { get; set; }
    public string Name { get; set; } = "";
    public long Score { get; set; }
    public int Avatar { get; set; }
}

[MemoryPackable]
public partial class MpRank
{
    public MpRankEntry[] Entries { get; set; } = [];
}

[MemoryPackable]
public partial class MpMap
{
    public int[] Tiles { get; set; } = [];
}

// ---------- 版本容错档（aix 定案用的写法：按声明顺序编号，只能末尾加字段） ----------

[MemoryPackable(GenerateType.VersionTolerant, SerializeLayout.Sequential)]
public partial class VtMove
{
    public long Id { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public float Yaw { get; set; }
    public int Seq { get; set; }
}

[MemoryPackable(GenerateType.VersionTolerant, SerializeLayout.Sequential)]
public partial class VtEntity
{
    public long Id { get; set; }
    public int Type { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Z { get; set; }
    public int Hp { get; set; }
}

[MemoryPackable(GenerateType.VersionTolerant, SerializeLayout.Sequential)]
public partial class VtAoi
{
    public VtEntity[] Entities { get; set; } = [];
}

[MemoryPackable(GenerateType.VersionTolerant, SerializeLayout.Sequential)]
public partial class VtChat
{
    public long Uid { get; set; }
    public string Name { get; set; } = "";
    public string Text { get; set; } = "";
    public long Time { get; set; }
    public int Channel { get; set; }
}

[MemoryPackable(GenerateType.VersionTolerant, SerializeLayout.Sequential)]
public partial class VtItem
{
    public long Uid { get; set; }
    public int CfgId { get; set; }
    public int Count { get; set; }
    public int Level { get; set; }
    public int Quality { get; set; }
}

[MemoryPackable(GenerateType.VersionTolerant, SerializeLayout.Sequential)]
public partial class VtBag
{
    public VtItem[] Items { get; set; } = [];
}

[MemoryPackable(GenerateType.VersionTolerant, SerializeLayout.Sequential)]
public partial class VtRankEntry
{
    public int Rank { get; set; }
    public string Name { get; set; } = "";
    public long Score { get; set; }
    public int Avatar { get; set; }
}

[MemoryPackable(GenerateType.VersionTolerant, SerializeLayout.Sequential)]
public partial class VtRank
{
    public VtRankEntry[] Entries { get; set; } = [];
}

[MemoryPackable(GenerateType.VersionTolerant, SerializeLayout.Sequential)]
public partial class VtMap
{
    public int[] Tiles { get; set; } = [];
}

// ---------- 非托管 struct 数组（MemoryPack 的招牌快路径：整段内存拷贝） ----------
// Pack=4 去掉尾部填充，28 字节/个；不写 Pack 的话布局自动对齐到 8，尾部多 4 字节零。

[MemoryPackable]
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public partial struct MpEntityStruct
{
    public long Id;
    public int Type;
    public float X;
    public float Y;
    public float Z;
    public int Hp;
}

[MemoryPackable]
public partial class MpAoiStruct
{
    public MpEntityStruct[] Entities { get; set; } = [];
}
