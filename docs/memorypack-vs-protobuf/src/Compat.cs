using System.Text;
using Google.Protobuf;
using MemoryPack;
using ProtoBuf;
using SerBench.Formats;
using Gpb = SerBench.Formats.Gpb;
using Sp = SprotoBench;

namespace SerBench;

// 版本兼容实验：Move 加一个字段后，新旧两端各自拿自己版本的类型去解对方的字节，看六个老字段还对不对。
// 两种改法 × 两个方向，每个格式各跑一遍：
//   末尾追加（新字段拿新编号） / 中间插入（声明位置在中间；按编号的格式新字段拿新编号，按位置的格式后面的字段顺延）
//   老字节 → 新类型            / 新字节 → 老类型
// 判定只看老字段：全对 = ok；不报错但有错 = SILENT CORRUPTION（最危险，业务拿错数据继续跑）；抛异常 = throws。
public static class Compat
{
    private const int ExtraValue = 7;
    private const float SpeedValue = 1.5f;

    private sealed class Variant
    {
        public required string Name { get; init; }
        public required byte[] OldBytes { get; init; }
        public required byte[] AppendBytes { get; init; }
        public required byte[] InsertBytes { get; init; }
        public required Func<byte[], MoveMsg> OldReader { get; init; }
        public required Func<byte[], MoveMsg> AppendReader { get; init; }
        public required Func<byte[], MoveMsg> InsertReader { get; init; }
    }

    private sealed record Result(string Format, string Change, string Direction, string Verdict, string Detail);

    private static readonly (string Change, string Title, string Note)[] Experiments =
    [
        ("append", "Append a field at the end",
            "The new field takes a new field number in by-number formats and a new last slot in by-position formats; existing fields keep their number/position."),
        ("insert", "Insert a field in the middle",
            "By-number formats (protobuf, sproto, MemoryPack explicit order): the new field takes a new number and it does not matter where it is declared. "
            + "By-position formats (MemoryPack object, sequential): the fields after the inserted one move by one slot."),
    ];

    public static void Run()
    {
        Directory.CreateDirectory("results");

        var variants = new[]
        {
            MemoryPackObject(),
            MemoryPackVersionTolerant(),
            MemoryPackExplicit(),
            GoogleProtobuf(),
            ProtobufNet(),
            Sproto(),
        };

        var results = new List<Result>();
        foreach (var v in variants)
        {
            // 自己解自己先过一遍，否则互解的判定没有意义
            Check(Judge(() => v.OldReader(v.OldBytes)), v.Name, "old type reading its own bytes");
            Check(Judge(() => v.AppendReader(v.AppendBytes)), v.Name, "append type reading its own bytes");
            Check(Judge(() => v.InsertReader(v.InsertBytes)), v.Name, "insert type reading its own bytes");

            results.Add(Try(v, "append", "old bytes -> new type", v.OldBytes, v.AppendReader));
            results.Add(Try(v, "append", "new bytes -> old type", v.AppendBytes, v.OldReader));
            results.Add(Try(v, "insert", "old bytes -> new type", v.OldBytes, v.InsertReader));
            results.Add(Try(v, "insert", "new bytes -> old type", v.InsertBytes, v.OldReader));
        }

        var md = BuildReport(variants, results);
        File.WriteAllText("results/compat.md", md);
        Console.WriteLine(md);
    }

    private static Result Try(Variant v, string change, string direction, byte[] bytes, Func<byte[], MoveMsg> reader)
    {
        var (verdict, detail) = Judge(() => reader(bytes));
        return new(v.Name, change, direction, verdict, detail);
    }

    private static void Check((string Verdict, string Detail) r, string format, string what)
    {
        if (r.Verdict != "ok")
            throw new InvalidOperationException($"{format}: {what} failed: {r.Verdict} {r.Detail}");
    }

    private static (string Verdict, string Detail) Judge(Func<MoveMsg> read)
    {
        try
        {
            var m = read();
            return m == Sample.Move
                ? ("ok", "")
                : ("SILENT CORRUPTION", $"decoded id={m.Id} x={m.X} y={m.Y} z={m.Z} yaw={m.Yaw} seq={m.Seq}");
        }
        catch (Exception e)
        {
            var type = e is AggregateException { InnerException: { } inner } ? inner.GetType().Name : e.GetType().Name;
            var msg = (e.Message ?? "").Replace("\r", " ").Replace("\n", " ");
            if (msg.Length > 120) msg = msg[..117] + "...";
            return ($"throws {type}", msg);
        }
    }

    private static string BuildReport(IReadOnlyList<Variant> variants, IReadOnlyList<Result> results)
    {
        var md = new StringBuilder();
        md.AppendLine("# Version compatibility: one field added to Move, each side decodes with its own type");
        md.AppendLine();
        md.AppendLine("Same sample as the other reports. The verdict looks at the six original fields (id/x/y/z/yaw/seq) only:");
        md.AppendLine("- ok: decode succeeded and all six original fields are correct (the new field is dropped by the old type / default 0 in the new type)");
        md.AppendLine("- SILENT CORRUPTION: decode succeeded but at least one original field is wrong; the receiver keeps running on bad data");
        md.AppendLine("- throws X: decode threw; the receiver can see it");
        md.AppendLine();

        foreach (var (change, title, note) in Experiments)
        {
            md.AppendLine($"## {title}");
            md.AppendLine();
            md.AppendLine(note);
            md.AppendLine();
            md.AppendLine("| Format | Bytes old / with new field | old bytes -> new type | new bytes -> old type |");
            md.AppendLine("|---|---|---|---|");
            foreach (var v in variants)
            {
                var a = Pick(results, v.Name, change, "old bytes -> new type");
                var b = Pick(results, v.Name, change, "new bytes -> old type");
                var bytes = change == "append" ? v.AppendBytes.Length : v.InsertBytes.Length;
                md.AppendLine($"| {v.Name} | {v.OldBytes.Length} / {bytes} | {Cell(a)} | {Cell(b)} |");
            }
            md.AppendLine();
        }
        return md.ToString();
    }

    private static Result Pick(IReadOnlyList<Result> results, string format, string change, string direction) =>
        results.First(r => r.Format == format && r.Change == change && r.Direction == direction);

    // 详情会进 markdown 表格单元格里，竖线会截断列、反引号会提前结束代码段
    private static string Cell(Result r) =>
        r.Verdict == "ok" ? "ok" : $"**{r.Verdict}** `{r.Detail.Replace("|", "\\|").Replace("`", "'")}`";

    private static T Null<T>() where T : class => throw new InvalidOperationException("codec decoded null");

    private static byte[] Pbn<T>(T value) where T : class
    {
        using var ms = new MemoryStream();
        Serializer.Serialize(ms, value);
        return ms.ToArray();
    }

    // ---------- 六个变体（m = 样本的六个老字段；新字段用 ExtraValue / SpeedValue）----------

    private static Variant MemoryPackObject()
    {
        var m = Sample.Move;
        return new()
        {
            Name = "MemoryPack/Object",
            OldBytes = MemoryPackSerializer.Serialize(Wire.MpMove()),
            AppendBytes = MemoryPackSerializer.Serialize(new MpMoveV2
            {
                Id = m.Id, X = m.X, Y = m.Y, Z = m.Z, Yaw = m.Yaw, Seq = m.Seq, Extra = ExtraValue,
            }),
            InsertBytes = MemoryPackSerializer.Serialize(new MpMoveV2Mid
            {
                Id = m.Id, X = m.X, Y = m.Y, Speed = SpeedValue, Z = m.Z, Yaw = m.Yaw, Seq = m.Seq,
            }),
            OldReader = b => Six(MemoryPackSerializer.Deserialize<MpMove>(b) ?? Null<MpMove>()),
            AppendReader = b => Six(MemoryPackSerializer.Deserialize<MpMoveV2>(b) ?? Null<MpMoveV2>()),
            InsertReader = b => Six(MemoryPackSerializer.Deserialize<MpMoveV2Mid>(b) ?? Null<MpMoveV2Mid>()),
        };
    }

    private static Variant MemoryPackVersionTolerant()
    {
        var m = Sample.Move;
        return new()
        {
            Name = "MemoryPack/VersionTolerant",
            OldBytes = MemoryPackSerializer.Serialize(Wire.VtMove()),
            AppendBytes = MemoryPackSerializer.Serialize(new VtMoveV2
            {
                Id = m.Id, X = m.X, Y = m.Y, Z = m.Z, Yaw = m.Yaw, Seq = m.Seq, Extra = ExtraValue,
            }),
            InsertBytes = MemoryPackSerializer.Serialize(new VtMoveV2Mid
            {
                Id = m.Id, X = m.X, Y = m.Y, Speed = SpeedValue, Z = m.Z, Yaw = m.Yaw, Seq = m.Seq,
            }),
            OldReader = b => Six(MemoryPackSerializer.Deserialize<VtMove>(b) ?? Null<VtMove>()),
            AppendReader = b => Six(MemoryPackSerializer.Deserialize<VtMoveV2>(b) ?? Null<VtMoveV2>()),
            InsertReader = b => Six(MemoryPackSerializer.Deserialize<VtMoveV2Mid>(b) ?? Null<VtMoveV2Mid>()),
        };
    }

    private static Variant MemoryPackExplicit()
    {
        var m = Sample.Move;
        return new()
        {
            Name = "MemoryPack/VT+Explicit order",
            OldBytes = MemoryPackSerializer.Serialize(new VtMoveExplicit
            {
                Id = m.Id, X = m.X, Y = m.Y, Z = m.Z, Yaw = m.Yaw, Seq = m.Seq,
            }),
            AppendBytes = MemoryPackSerializer.Serialize(new VtMoveV2Explicit
            {
                Id = m.Id, X = m.X, Y = m.Y, Z = m.Z, Yaw = m.Yaw, Seq = m.Seq, Extra = ExtraValue,
            }),
            InsertBytes = MemoryPackSerializer.Serialize(new VtMoveV2MidExplicit
            {
                Id = m.Id, X = m.X, Y = m.Y, Speed = SpeedValue, Z = m.Z, Yaw = m.Yaw, Seq = m.Seq,
            }),
            OldReader = b => Six(MemoryPackSerializer.Deserialize<VtMoveExplicit>(b) ?? Null<VtMoveExplicit>()),
            AppendReader = b => Six(MemoryPackSerializer.Deserialize<VtMoveV2Explicit>(b) ?? Null<VtMoveV2Explicit>()),
            InsertReader = b => Six(MemoryPackSerializer.Deserialize<VtMoveV2MidExplicit>(b) ?? Null<VtMoveV2MidExplicit>()),
        };
    }

    private static Variant GoogleProtobuf()
    {
        var m = Sample.Move;
        return new()
        {
            Name = "Google.Protobuf",
            OldBytes = new Gpb.Move { Id = m.Id, X = m.X, Y = m.Y, Z = m.Z, Yaw = m.Yaw, Seq = m.Seq }.ToByteArray(),
            AppendBytes = new Gpb.MoveV2 { Id = m.Id, X = m.X, Y = m.Y, Z = m.Z, Yaw = m.Yaw, Seq = m.Seq, Extra = ExtraValue }.ToByteArray(),
            InsertBytes = new Gpb.MoveV2Mid { Id = m.Id, X = m.X, Y = m.Y, Speed = SpeedValue, Z = m.Z, Yaw = m.Yaw, Seq = m.Seq }.ToByteArray(),
            OldReader = b => Six(Gpb.Move.Parser.ParseFrom(b)),
            AppendReader = b => Six(Gpb.MoveV2.Parser.ParseFrom(b)),
            InsertReader = b => Six(Gpb.MoveV2Mid.Parser.ParseFrom(b)),
        };
    }

    private static Variant ProtobufNet()
    {
        var m = Sample.Move;
        return new()
        {
            Name = "protobuf-net",
            OldBytes = Pbn(Wire.PMove()),
            AppendBytes = Pbn(new PbnMoveV2
            {
                Id = m.Id, X = m.X, Y = m.Y, Z = m.Z, Yaw = m.Yaw, Seq = m.Seq, Extra = ExtraValue,
            }),
            InsertBytes = Pbn(new PbnMoveV2Mid
            {
                Id = m.Id, X = m.X, Y = m.Y, Speed = SpeedValue, Z = m.Z, Yaw = m.Yaw, Seq = m.Seq,
            }),
            OldReader = b => Six(Serializer.Deserialize<PbnMove>((ReadOnlySpan<byte>)b)),
            AppendReader = b => Six(Serializer.Deserialize<PbnMoveV2>((ReadOnlySpan<byte>)b)),
            InsertReader = b => Six(Serializer.Deserialize<PbnMoveV2Mid>((ReadOnlySpan<byte>)b)),
        };
    }

    private static Variant Sproto()
    {
        var m = Sample.Move;
        return new()
        {
            Name = "sproto",
            OldBytes = new Sp.Move { id = m.Id, x = m.X, y = m.Y, z = m.Z, yaw = m.Yaw, seq = m.Seq }.encode(),
            AppendBytes = new Sp.MoveV2 { id = m.Id, x = m.X, y = m.Y, z = m.Z, yaw = m.Yaw, seq = m.Seq, extra = ExtraValue }.encode(),
            InsertBytes = new Sp.MoveV2Mid { id = m.Id, x = m.X, y = m.Y, speed = SpeedValue, z = m.Z, yaw = m.Yaw, seq = m.Seq }.encode(),
            OldReader = b => Six(new Sp.Move(b)),
            AppendReader = b => Six(new Sp.MoveV2(b)),
            InsertReader = b => Six(new Sp.MoveV2Mid(b)),
        };
    }

    // ---------- 从各家的类型里取六个老字段 ----------

    private static MoveMsg Six(MpMove m) => new(m.Id, m.X, m.Y, m.Z, m.Yaw, m.Seq);
    private static MoveMsg Six(MpMoveV2 m) => new(m.Id, m.X, m.Y, m.Z, m.Yaw, m.Seq);
    private static MoveMsg Six(MpMoveV2Mid m) => new(m.Id, m.X, m.Y, m.Z, m.Yaw, m.Seq);
    private static MoveMsg Six(VtMove m) => new(m.Id, m.X, m.Y, m.Z, m.Yaw, m.Seq);
    private static MoveMsg Six(VtMoveV2 m) => new(m.Id, m.X, m.Y, m.Z, m.Yaw, m.Seq);
    private static MoveMsg Six(VtMoveV2Mid m) => new(m.Id, m.X, m.Y, m.Z, m.Yaw, m.Seq);
    private static MoveMsg Six(VtMoveExplicit m) => new(m.Id, m.X, m.Y, m.Z, m.Yaw, m.Seq);
    private static MoveMsg Six(VtMoveV2Explicit m) => new(m.Id, m.X, m.Y, m.Z, m.Yaw, m.Seq);
    private static MoveMsg Six(VtMoveV2MidExplicit m) => new(m.Id, m.X, m.Y, m.Z, m.Yaw, m.Seq);
    private static MoveMsg Six(Gpb.Move m) => new(m.Id, m.X, m.Y, m.Z, m.Yaw, m.Seq);
    private static MoveMsg Six(Gpb.MoveV2 m) => new(m.Id, m.X, m.Y, m.Z, m.Yaw, m.Seq);
    private static MoveMsg Six(Gpb.MoveV2Mid m) => new(m.Id, m.X, m.Y, m.Z, m.Yaw, m.Seq);
    private static MoveMsg Six(PbnMove m) => new(m.Id, m.X, m.Y, m.Z, m.Yaw, m.Seq);
    private static MoveMsg Six(PbnMoveV2 m) => new(m.Id, m.X, m.Y, m.Z, m.Yaw, m.Seq);
    private static MoveMsg Six(PbnMoveV2Mid m) => new(m.Id, m.X, m.Y, m.Z, m.Yaw, m.Seq);
    // sproto 存不了 float32，坐标是 double，这里转回 float 与样本比
    private static MoveMsg Six(Sp.Move m) => new(m.id, (float)m.x, (float)m.y, (float)m.z, (float)m.yaw, (int)m.seq);
    private static MoveMsg Six(Sp.MoveV2 m) => new(m.id, (float)m.x, (float)m.y, (float)m.z, (float)m.yaw, (int)m.seq);
    private static MoveMsg Six(Sp.MoveV2Mid m) => new(m.id, (float)m.x, (float)m.y, (float)m.z, (float)m.yaw, (int)m.seq);
}
