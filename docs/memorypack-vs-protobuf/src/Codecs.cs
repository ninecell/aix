using System.Buffers;
using Google.Protobuf;
using MemoryPack;
using ProtoBuf;
using SerBench.Formats;

namespace SerBench;

// ---------- 适配器：把各库的 API 收敛到 Codec<T> 的四个动作上 ----------

public sealed class MpCodec<T> : Codec<T> where T : class, new()
{
    private readonly Func<T> build;
    private readonly Func<T, bool> eq;
    private readonly ArrayBufferWriter<byte> writer = new();

    public MpCodec(string variant, string shape, Func<T> build, Func<T, bool> eq)
        : base("MemoryPack", variant, shape)
    {
        this.build = build;
        this.eq = eq;
    }

    protected override T BuildSample() => build();
    protected override bool MatchesSample(T o) => eq(o);

    public override byte[] Encode(T v) => MemoryPackSerializer.Serialize(v);
    // 对象头是 0xFF 时库不抛异常、返回 null，稳定性测试要看到这个 null，所以这里不转成异常
    public override T? Decode(byte[] data) => MemoryPackSerializer.Deserialize<T>(data);

    public override int EncodeReuse(T v)
    {
        writer.Clear();
        MemoryPackSerializer.Serialize(writer, v);
        return writer.WrittenCount;
    }

    public override ReadOnlySpan<byte> ReuseEncoded => writer.WrittenSpan;

    public override void DecodeInto(byte[] data, T target)
    {
        MemoryPackSerializer.Deserialize<T>(data, ref target);
    }
}

public sealed class GpbCodec<T> : Codec<T> where T : class, IMessage<T>, new()
{
    private readonly Func<T> build;
    private readonly Func<T, bool> eq;
    private readonly Action<T> clear;
    private int reuseLen;

    public GpbCodec(string shape, Func<T> build, Func<T, bool> eq, Action<T> clear) : base("Google.Protobuf", "", shape)
    {
        this.build = build;
        this.eq = eq;
        this.clear = clear;
    }

    protected override T BuildSample() => build();
    protected override bool MatchesSample(T o) => eq(o);

    public override byte[] Encode(T v) => v.ToByteArray();
    public override T? Decode(byte[] data)
    {
        var m = new T();
        m.MergeFrom(data);
        return m;
    }

    public override int EncodeReuse(T v)
    {
        // WriteTo(Span) 要求 span 长度恰好等于消息长度（多了会报 "Did not write as much data as expected"）
        reuseLen = v.CalculateSize();
        v.WriteTo(Out.AsSpan(0, reuseLen));
        return reuseLen;
    }

    public override ReadOnlySpan<byte> ReuseEncoded => Out.AsSpan(0, reuseLen);

    // MergeFrom 对 repeated 字段是追加语义；Google.Protobuf 3.36 的生成类没有 Clear()，只能逐个清 repeated 字段
    public override void DecodeInto(byte[] data, T target)
    {
        clear(target);
        target.MergeFrom(data);
    }
}

public sealed class PbnCodec<T> : Codec<T> where T : class, new()
{
    private readonly Func<T> build;
    private readonly Func<T, bool> eq;
    private readonly Action<T> clear;
    // protobuf-net 3 没有直接给 byte[] / Span<byte> 的写接口，只有 IBufferWriter<byte>：两种写法都经由它
    private readonly ArrayBufferWriter<byte> writer = new();

    public PbnCodec(string shape, Func<T> build, Func<T, bool> eq, Action<T> clear) : base("protobuf-net", "", shape)
    {
        this.build = build;
        this.eq = eq;
        this.clear = clear;
    }

    protected override T BuildSample() => build();
    protected override bool MatchesSample(T o) => eq(o);

    public override byte[] Encode(T v)
    {
        var w = new ArrayBufferWriter<byte>();
        Serializer.Serialize(w, v);
        return w.WrittenSpan.ToArray();
    }

    public override T? Decode(byte[] data) => Serializer.Deserialize<T>(data);

    public override int EncodeReuse(T v)
    {
        writer.Clear();
        Serializer.Serialize(writer, v);
        return writer.WrittenCount;
    }

    public override ReadOnlySpan<byte> ReuseEncoded => writer.WrittenSpan;

    // 第二个参数传已有对象 = 往它里面合并（protobuf-net 的"覆写旧对象"入口）。
    // 合并对集合成员是追加语义，数组成员也一样（实测：40 个实体反复合并进同一个对象，单次分配涨到 8 MB），
    // 所以必须先把集合清空，否则测的是"列表无限变长"而不是稳态覆写。
    public override void DecodeInto(byte[] data, T target)
    {
        clear(target);
        Serializer.Deserialize<T>(data, target);
    }
}

public sealed class SpCodec<T> : Codec<T> where T : Sproto.SprotoTypeBase, new()
{
    private readonly Func<T> build;
    private readonly Func<T, bool> eq;
    private readonly bool packed;
    private readonly Sproto.SprotoStream stream = new();
    private readonly Sproto.SprotoPack packer = new();
    private int reuseLen;
    private byte[] reusePacked = [];

    public SpCodec(string variant, string shape, bool packed, Func<T> build, Func<T, bool> eq)
        : base("sproto", variant, shape)
    {
        this.build = build;
        this.eq = eq;
        this.packed = packed;
    }

    protected override T BuildSample() => build();
    protected override bool MatchesSample(T o) => eq(o);

    public override byte[] Encode(T v)
    {
        var raw = v.encode();
        return packed ? packer.pack(raw) : raw;
    }

    public override T? Decode(byte[] data)
    {
        var obj = new T();
        obj.init(packed ? packer.unpack(data) : data);
        return obj;
    }

    // 复用写法只能复用 SprotoStream；pack 的输出在这个实现里永远是新数组，省不掉
    public override int EncodeReuse(T v)
    {
        reuseLen = v.encode(stream);
        stream.Seek(0, System.IO.SeekOrigin.Begin);
        if (packed)
        {
            reusePacked = packer.pack(stream.Buffer, reuseLen);
            return reusePacked.Length;
        }
        return reuseLen;
    }

    public override ReadOnlySpan<byte> ReuseEncoded => packed ? reusePacked : stream.Buffer.AsSpan(0, reuseLen);

    public override void DecodeInto(byte[] data, T target) => target.init(packed ? packer.unpack(data) : data);
}

// ---------- 样本构造与逐字段比对（每种线格式一套，因为字段类型不同） ----------

internal static class Fix
{
    // 坐标 *1000 存整数（sproto 定点语义）
    public static long M(double f) => (long)MathF.Round((float)f * 1000f);
}

internal static class Wire
{
    private static bool SameN<A, B>(IReadOnlyList<A> a, B[] b, Func<A, B, bool> eq) =>
        a.Count == b.Length && a.Zip(b).All(p => eq(p.First, p.Second));

    // ---- MemoryPack ----
    public static MpMove MpMove() => new() { Id = Sample.Move.Id, X = Sample.Move.X, Y = Sample.Move.Y, Z = Sample.Move.Z, Yaw = Sample.Move.Yaw, Seq = Sample.Move.Seq };
    public static bool Eq(MpMove o) => Sample.Same(Sample.Move, o.Id, o.X, o.Y, o.Z, o.Yaw, o.Seq);
    public static VtMove VtMove() => new() { Id = Sample.Move.Id, X = Sample.Move.X, Y = Sample.Move.Y, Z = Sample.Move.Z, Yaw = Sample.Move.Yaw, Seq = Sample.Move.Seq };
    public static bool Eq(VtMove o) => Sample.Same(Sample.Move, o.Id, o.X, o.Y, o.Z, o.Yaw, o.Seq);

    public static MpEntity[] MpEntities() => Sample.Aoi.Entities.Select(e => new MpEntity { Id = e.Id, Type = e.Type, X = e.X, Y = e.Y, Z = e.Z, Hp = e.Hp }).ToArray();
    public static bool Eq(EntityMsg s, MpEntity e) => e.Id == s.Id && e.Type == s.Type && e.X == s.X && e.Y == s.Y && e.Z == s.Z && e.Hp == s.Hp;
    public static MpAoi MpAoi() => new() { Entities = MpEntities() };
    public static bool Eq(MpAoi o) => SameN(Sample.Aoi.Entities, o.Entities, Eq);
    public static VtAoi VtAoi() => new() { Entities = Sample.Aoi.Entities.Select(e => new VtEntity { Id = e.Id, Type = e.Type, X = e.X, Y = e.Y, Z = e.Z, Hp = e.Hp }).ToArray() };
    public static bool Eq(VtAoi o) => SameN(Sample.Aoi.Entities, o.Entities, (s, e) => s.Id == e.Id && s.Type == e.Type && s.X == e.X && s.Y == e.Y && s.Z == e.Z && s.Hp == e.Hp);
    public static MpAoiStruct MpAoiStruct() => new() { Entities = Sample.Aoi.Entities.Select(e => new MpEntityStruct { Id = e.Id, Type = e.Type, X = e.X, Y = e.Y, Z = e.Z, Hp = e.Hp }).ToArray() };
    public static bool Eq(MpAoiStruct o) => SameN(Sample.Aoi.Entities, o.Entities, (s, e) => s.Id == e.Id && s.Type == e.Type && s.X == e.X && s.Y == e.Y && s.Z == e.Z && s.Hp == e.Hp);

    public static MpChat MpChat() => new() { Uid = Sample.Chat.Uid, Name = Sample.Chat.Name, Text = Sample.Chat.Text, Time = Sample.Chat.Time, Channel = Sample.Chat.Channel };
    public static bool Eq(MpChat o) => o.Uid == Sample.Chat.Uid && o.Name == Sample.Chat.Name && o.Text == Sample.Chat.Text && o.Time == Sample.Chat.Time && o.Channel == Sample.Chat.Channel;
    public static VtChat VtChat() => new() { Uid = Sample.Chat.Uid, Name = Sample.Chat.Name, Text = Sample.Chat.Text, Time = Sample.Chat.Time, Channel = Sample.Chat.Channel };
    public static bool Eq(VtChat o) => o.Uid == Sample.Chat.Uid && o.Name == Sample.Chat.Name && o.Text == Sample.Chat.Text && o.Time == Sample.Chat.Time && o.Channel == Sample.Chat.Channel;

    public static MpItem[] MpItems() => Sample.Bag.Items.Select(i => new MpItem { Uid = i.Uid, CfgId = i.CfgId, Count = i.Count, Level = i.Level, Quality = i.Quality }).ToArray();
    public static bool Eq(ItemMsg s, MpItem o) => o.Uid == s.Uid && o.CfgId == s.CfgId && o.Count == s.Count && o.Level == s.Level && o.Quality == s.Quality;
    public static MpBag MpBag() => new() { Items = MpItems() };
    public static bool Eq(MpBag o) => SameN(Sample.Bag.Items, o.Items, Eq);
    public static VtBag VtBag() => new() { Items = Sample.Bag.Items.Select(i => new VtItem { Uid = i.Uid, CfgId = i.CfgId, Count = i.Count, Level = i.Level, Quality = i.Quality }).ToArray() };
    public static bool Eq(VtBag o) => SameN(Sample.Bag.Items, o.Items, (s, i) => s.Uid == i.Uid && s.CfgId == i.CfgId && s.Count == i.Count && s.Level == i.Level && s.Quality == i.Quality);

    public static MpRankEntry[] MpEntries() => Sample.Rank.Entries.Select(e => new MpRankEntry { Rank = e.Rank, Name = e.Name, Score = e.Score, Avatar = e.Avatar }).ToArray();
    public static bool Eq(RankEntryMsg s, MpRankEntry o) => o.Rank == s.Rank && o.Name == s.Name && o.Score == s.Score && o.Avatar == s.Avatar;
    public static MpRank MpRank() => new() { Entries = MpEntries() };
    public static bool Eq(MpRank o) => SameN(Sample.Rank.Entries, o.Entries, Eq);
    public static VtRank VtRank() => new() { Entries = Sample.Rank.Entries.Select(e => new VtRankEntry { Rank = e.Rank, Name = e.Name, Score = e.Score, Avatar = e.Avatar }).ToArray() };
    public static bool Eq(VtRank o) => SameN(Sample.Rank.Entries, o.Entries, (s, e) => s.Rank == e.Rank && s.Name == e.Name && s.Score == e.Score && s.Avatar == e.Avatar);

    // 样本数组拷一份：Value 以后若被拿去覆写解码，不能把共享的样本改掉
    public static MpMap MpMap() => new() { Tiles = (int[])Sample.Map.Tiles.Clone() };
    public static bool Eq(MpMap o) => o.Tiles.AsSpan().SequenceEqual(Sample.Map.Tiles);
    public static VtMap VtMap() => new() { Tiles = (int[])Sample.Map.Tiles.Clone() };
    public static bool Eq(VtMap o) => o.Tiles.AsSpan().SequenceEqual(Sample.Map.Tiles);

    // ---- Google.Protobuf ----
    public static Formats.Gpb.Move GMove() => new() { Id = Sample.Move.Id, X = Sample.Move.X, Y = Sample.Move.Y, Z = Sample.Move.Z, Yaw = Sample.Move.Yaw, Seq = Sample.Move.Seq };
    public static bool Eq(Formats.Gpb.Move o) => Sample.Same(Sample.Move, o.Id, o.X, o.Y, o.Z, o.Yaw, o.Seq);
    public static Formats.Gpb.Aoi GAoi() => new() { Entities = { Sample.Aoi.Entities.Select(e => new Formats.Gpb.Entity { Id = e.Id, Type = e.Type, X = e.X, Y = e.Y, Z = e.Z, Hp = e.Hp }) } };
    public static bool Eq(Formats.Gpb.Aoi o) => o.Entities.Count == Sample.Aoi.Entities.Count && Sample.Aoi.Entities.Zip(o.Entities).All(p => p.First.Id == p.Second.Id && p.First.Type == p.Second.Type && p.First.X == p.Second.X && p.First.Y == p.Second.Y && p.First.Z == p.Second.Z && p.First.Hp == p.Second.Hp);
    public static Formats.Gpb.Chat GChat() => new() { Uid = Sample.Chat.Uid, Name = Sample.Chat.Name, Text = Sample.Chat.Text, Time = Sample.Chat.Time, Channel = Sample.Chat.Channel };
    public static bool Eq(Formats.Gpb.Chat o) => o.Uid == Sample.Chat.Uid && o.Name == Sample.Chat.Name && o.Text == Sample.Chat.Text && o.Time == Sample.Chat.Time && o.Channel == Sample.Chat.Channel;
    public static Formats.Gpb.Bag GBag() => new() { Items = { Sample.Bag.Items.Select(i => new Formats.Gpb.Item { Uid = i.Uid, CfgId = i.CfgId, Count = i.Count, Level = i.Level, Quality = i.Quality }) } };
    public static bool Eq(Formats.Gpb.Bag o) => o.Items.Count == Sample.Bag.Items.Count && Sample.Bag.Items.Zip(o.Items).All(p => p.First.Uid == p.Second.Uid && p.First.CfgId == p.Second.CfgId && p.First.Count == p.Second.Count && p.First.Level == p.Second.Level && p.First.Quality == p.Second.Quality);
    public static Formats.Gpb.Rank GRank() => new() { Entries = { Sample.Rank.Entries.Select(e => new Formats.Gpb.RankEntry { Rank = e.Rank, Name = e.Name, Score = e.Score, Avatar = e.Avatar }) } };
    public static bool Eq(Formats.Gpb.Rank o) => o.Entries.Count == Sample.Rank.Entries.Count && Sample.Rank.Entries.Zip(o.Entries).All(p => p.First.Rank == p.Second.Rank && p.First.Name == p.Second.Name && p.First.Score == p.Second.Score && p.First.Avatar == p.Second.Avatar);
    public static Formats.Gpb.Map GMap() => new() { Tiles = { Sample.Map.Tiles } };
    public static bool Eq(Formats.Gpb.Map o) => o.Tiles.SequenceEqual(Sample.Map.Tiles);

    // ---- protobuf-net ----
    public static PbnMove PMove() => new() { Id = Sample.Move.Id, X = Sample.Move.X, Y = Sample.Move.Y, Z = Sample.Move.Z, Yaw = Sample.Move.Yaw, Seq = Sample.Move.Seq };
    public static bool Eq(PbnMove o) => Sample.Same(Sample.Move, o.Id, o.X, o.Y, o.Z, o.Yaw, o.Seq);
    public static PbnEntity[] PEntities() => Sample.Aoi.Entities.Select(e => new PbnEntity { Id = e.Id, Type = e.Type, X = e.X, Y = e.Y, Z = e.Z, Hp = e.Hp }).ToArray();
    public static bool Eq(EntityMsg s, PbnEntity o) => o.Id == s.Id && o.Type == s.Type && o.X == s.X && o.Y == s.Y && o.Z == s.Z && o.Hp == s.Hp;
    public static PbnAoi PAoi() => new() { Entities = PEntities() };
    public static bool Eq(PbnAoi o) => SameN(Sample.Aoi.Entities, o.Entities, Eq);
    public static PbnChat PChat() => new() { Uid = Sample.Chat.Uid, Name = Sample.Chat.Name, Text = Sample.Chat.Text, Time = Sample.Chat.Time, Channel = Sample.Chat.Channel };
    public static bool Eq(PbnChat o) => o.Uid == Sample.Chat.Uid && o.Name == Sample.Chat.Name && o.Text == Sample.Chat.Text && o.Time == Sample.Chat.Time && o.Channel == Sample.Chat.Channel;
    public static PbnItem[] PItems() => Sample.Bag.Items.Select(i => new PbnItem { Uid = i.Uid, CfgId = i.CfgId, Count = i.Count, Level = i.Level, Quality = i.Quality }).ToArray();
    public static bool Eq(ItemMsg s, PbnItem o) => o.Uid == s.Uid && o.CfgId == s.CfgId && o.Count == s.Count && o.Level == s.Level && o.Quality == s.Quality;
    public static PbnBag PBag() => new() { Items = PItems() };
    public static bool Eq(PbnBag o) => SameN(Sample.Bag.Items, o.Items, Eq);
    public static PbnRankEntry[] PEntries() => Sample.Rank.Entries.Select(e => new PbnRankEntry { Rank = e.Rank, Name = e.Name, Score = e.Score, Avatar = e.Avatar }).ToArray();
    public static bool Eq(RankEntryMsg s, PbnRankEntry o) => o.Rank == s.Rank && o.Name == s.Name && o.Score == s.Score && o.Avatar == s.Avatar;
    public static PbnRank PRank() => new() { Entries = PEntries() };
    public static bool Eq(PbnRank o) => SameN(Sample.Rank.Entries, o.Entries, Eq);
    public static PbnMap PMap() => new() { Tiles = (int[])Sample.Map.Tiles.Clone() };
    public static bool Eq(PbnMap o) => o.Tiles.AsSpan().SequenceEqual(Sample.Map.Tiles);

    // ---- sproto（double 版 / 定点整数版） ----
    public static SprotoBench.Move SMove() => new() { id = Sample.Move.Id, x = Sample.Move.X, y = Sample.Move.Y, z = Sample.Move.Z, yaw = Sample.Move.Yaw, seq = Sample.Move.Seq };
    public static bool Eq(SprotoBench.Move o) => Sample.Same(Sample.Move, o.id, o.x, o.y, o.z, o.yaw, o.seq);
    public static SprotoBench.MoveFix SMoveFix() => new() { id = Sample.Move.Id, x = Fix.M(Sample.Move.X), y = Fix.M(Sample.Move.Y), z = Fix.M(Sample.Move.Z), yaw = Fix.M(Sample.Move.Yaw), seq = Sample.Move.Seq };
    public static bool Eq(SprotoBench.MoveFix o) => o.id == Sample.Move.Id && o.x == Fix.M(Sample.Move.X) && o.y == Fix.M(Sample.Move.Y) && o.z == Fix.M(Sample.Move.Z) && o.yaw == Fix.M(Sample.Move.Yaw) && o.seq == Sample.Move.Seq;

    public static List<SprotoBench.Entity> SEntities() =>
        Sample.Aoi.Entities.Select(e => new SprotoBench.Entity { id = e.Id, type = e.Type, x = e.X, y = e.Y, z = e.Z, hp = e.Hp }).ToList();

    public static SprotoBench.Aoi SAoi() => new() { entity = SEntities() };
    public static SprotoBench.AoiFix SAoiFix() => new() { entity = SEntitiesFix() };
    public static SprotoBench.Bag SBag() => new() { item = SItems() };
    public static SprotoBench.Rank SRank() => new() { entry = SEntries() };
    public static SprotoBench.Map SMap() => new() { tiles = STiles() };

    public static bool Eq(SprotoBench.Aoi o) => o.entity != null && o.entity.Count == Sample.Aoi.Entities.Count && Sample.Aoi.Entities.Zip(o.entity).All(p => p.First.Id == p.Second.id && p.First.Type == p.Second.type && p.First.X == p.Second.x && p.First.Y == p.Second.y && p.First.Z == p.Second.z && p.First.Hp == p.Second.hp);
    public static List<SprotoBench.EntityFix> SEntitiesFix() => Sample.Aoi.Entities.Select(e => new SprotoBench.EntityFix { id = e.Id, type = e.Type, x = Fix.M(e.X), y = Fix.M(e.Y), z = Fix.M(e.Z), hp = e.Hp }).ToList();
    public static bool Eq(SprotoBench.AoiFix o) => o.entity != null && o.entity.Count == Sample.Aoi.Entities.Count && Sample.Aoi.Entities.Zip(o.entity).All(p => p.First.Id == p.Second.id && p.First.Type == p.Second.type && Fix.M(p.First.X) == p.Second.x && Fix.M(p.First.Y) == p.Second.y && Fix.M(p.First.Z) == p.Second.z && p.First.Hp == p.Second.hp);

    public static SprotoBench.Chat SChat() => new() { uid = Sample.Chat.Uid, name = Sample.Chat.Name, text = Sample.Chat.Text, time = Sample.Chat.Time, channel = Sample.Chat.Channel };
    public static bool Eq(SprotoBench.Chat o) => o.uid == Sample.Chat.Uid && o.name == Sample.Chat.Name && o.text == Sample.Chat.Text && o.time == Sample.Chat.Time && o.channel == Sample.Chat.Channel;
    public static List<SprotoBench.Item> SItems() => Sample.Bag.Items.Select(i => new SprotoBench.Item { uid = i.Uid, cfg_id = i.CfgId, count = i.Count, level = i.Level, quality = i.Quality }).ToList();
    public static bool Eq(SprotoBench.Bag o) => o.item != null && o.item.Count == Sample.Bag.Items.Count && Sample.Bag.Items.Zip(o.item).All(p => p.First.Uid == p.Second.uid && p.First.CfgId == p.Second.cfg_id && p.First.Count == p.Second.count && p.First.Level == p.Second.level && p.First.Quality == p.Second.quality);
    public static List<SprotoBench.RankEntry> SEntries() => Sample.Rank.Entries.Select(e => new SprotoBench.RankEntry { rank = e.Rank, name = e.Name, score = e.Score, avatar = e.Avatar }).ToList();
    public static bool Eq(SprotoBench.Rank o) => o.entry != null && o.entry.Count == Sample.Rank.Entries.Count && Sample.Rank.Entries.Zip(o.entry).All(p => p.First.Rank == p.Second.rank && p.First.Name == p.Second.name && p.First.Score == p.Second.score && p.First.Avatar == p.Second.avatar);
    public static List<long> STiles() => Sample.Map.Tiles.Select(t => (long)t).ToList();
    public static bool Eq(SprotoBench.Map o) => o.tiles != null && o.tiles.Count == Sample.Map.Tiles.Length && Sample.Map.Tiles.Zip(o.tiles).All(p => p.First == p.Second);
}

// ---------- 注册表：所有"格式 × 消息形状"组合 ----------

public static class Registry
{
    private static readonly string[] Shapes = ["Move", "Aoi", "Chat", "Bag", "Rank", "Map"];

    public static readonly ICodec[] All =
    [
        // Move
        new MpCodec<MpMove>("Object", "Move", Wire.MpMove, Wire.Eq),
        new MpCodec<VtMove>("VersionTolerant", "Move", Wire.VtMove, Wire.Eq),
        new GpbCodec<Formats.Gpb.Move>("Move", Wire.GMove, Wire.Eq, _ => { }),
        new PbnCodec<PbnMove>("Move", Wire.PMove, Wire.Eq, _ => { }),
        new SpCodec<SprotoBench.Move>("", "Move", false, Wire.SMove, Wire.Eq),
        new SpCodec<SprotoBench.Move>("packed", "Move", true, Wire.SMove, Wire.Eq),
        new SpCodec<SprotoBench.MoveFix>("fixed-int", "Move", false, Wire.SMoveFix, Wire.Eq) { Speed = false },
        new SpCodec<SprotoBench.MoveFix>("fixed-int packed", "Move", true, Wire.SMoveFix, Wire.Eq) { Speed = false },

        // Aoi
        new MpCodec<MpAoi>("Object", "Aoi", Wire.MpAoi, Wire.Eq),
        new MpCodec<VtAoi>("VersionTolerant", "Aoi", Wire.VtAoi, Wire.Eq),
        new MpCodec<MpAoiStruct>("struct-array", "Aoi", Wire.MpAoiStruct, Wire.Eq),
        new GpbCodec<Formats.Gpb.Aoi>("Aoi", Wire.GAoi, Wire.Eq, m => m.Entities.Clear()),
        new PbnCodec<PbnAoi>("Aoi", Wire.PAoi, Wire.Eq, m => m.Entities = []),
        new SpCodec<SprotoBench.Aoi>("", "Aoi", false, Wire.SAoi, Wire.Eq),
        new SpCodec<SprotoBench.Aoi>("packed", "Aoi", true, Wire.SAoi, Wire.Eq),
        new SpCodec<SprotoBench.AoiFix>("fixed-int", "Aoi", false, Wire.SAoiFix, Wire.Eq) { Speed = false },
        new SpCodec<SprotoBench.AoiFix>("fixed-int packed", "Aoi", true, Wire.SAoiFix, Wire.Eq) { Speed = false },

        // Chat
        new MpCodec<MpChat>("Object", "Chat", Wire.MpChat, Wire.Eq),
        new MpCodec<VtChat>("VersionTolerant", "Chat", Wire.VtChat, Wire.Eq),
        new GpbCodec<Formats.Gpb.Chat>("Chat", Wire.GChat, Wire.Eq, _ => { }),
        new PbnCodec<PbnChat>("Chat", Wire.PChat, Wire.Eq, _ => { }),
        new SpCodec<SprotoBench.Chat>("", "Chat", false, Wire.SChat, Wire.Eq),
        new SpCodec<SprotoBench.Chat>("packed", "Chat", true, Wire.SChat, Wire.Eq),

        // Bag
        new MpCodec<MpBag>("Object", "Bag", Wire.MpBag, Wire.Eq),
        new MpCodec<VtBag>("VersionTolerant", "Bag", Wire.VtBag, Wire.Eq),
        new GpbCodec<Formats.Gpb.Bag>("Bag", Wire.GBag, Wire.Eq, m => m.Items.Clear()),
        new PbnCodec<PbnBag>("Bag", Wire.PBag, Wire.Eq, m => m.Items = []),
        new SpCodec<SprotoBench.Bag>("", "Bag", false, Wire.SBag, Wire.Eq),
        new SpCodec<SprotoBench.Bag>("packed", "Bag", true, Wire.SBag, Wire.Eq),

        // Rank
        new MpCodec<MpRank>("Object", "Rank", Wire.MpRank, Wire.Eq),
        new MpCodec<VtRank>("VersionTolerant", "Rank", Wire.VtRank, Wire.Eq),
        new GpbCodec<Formats.Gpb.Rank>("Rank", Wire.GRank, Wire.Eq, m => m.Entries.Clear()),
        new PbnCodec<PbnRank>("Rank", Wire.PRank, Wire.Eq, m => m.Entries = []),
        new SpCodec<SprotoBench.Rank>("", "Rank", false, Wire.SRank, Wire.Eq),
        new SpCodec<SprotoBench.Rank>("packed", "Rank", true, Wire.SRank, Wire.Eq),

        // Map
        new MpCodec<MpMap>("Object", "Map", Wire.MpMap, Wire.Eq),
        new MpCodec<VtMap>("VersionTolerant", "Map", Wire.VtMap, Wire.Eq),
        new GpbCodec<Formats.Gpb.Map>("Map", Wire.GMap, Wire.Eq, m => m.Tiles.Clear()),
        new PbnCodec<PbnMap>("Map", Wire.PMap, Wire.Eq, m => m.Tiles = []),
        new SpCodec<SprotoBench.Map>("", "Map", false, Wire.SMap, Wire.Eq),
        new SpCodec<SprotoBench.Map>("packed", "Map", true, Wire.SMap, Wire.Eq),
    ];

    // BenchmarkDotNet 跑在同一个进程里，不会经过 Program.Main：构造函数里把全部样本初始化好，谁先用谁触发
    static Registry() => InitAll();

    public static ICodec Find(string key) => All.FirstOrDefault(c => c.Key == key) ?? throw new ArgumentException($"unknown codec {key}");

    public static void InitAll()
    {
        foreach (var c in All) c.Init();
    }

    // BenchmarkDotNet 的 ParamsSource：每个形状一组，只含进速度基准的
    public static IEnumerable<ICodec> Of(string shape) => All.Where(c => c.Shape == shape && c.Speed);

    public static IEnumerable<ICodec> MoveBench() => Of("Move");
    public static IEnumerable<ICodec> AoiBench() => Of("Aoi");
    public static IEnumerable<ICodec> ChatBench() => Of("Chat");
    public static IEnumerable<ICodec> BagBench() => Of("Bag");
    public static IEnumerable<ICodec> RankBench() => Of("Rank");
    public static IEnumerable<ICodec> MapBench() => Of("Map");

    public static string[] ShapeList => Shapes;
}
