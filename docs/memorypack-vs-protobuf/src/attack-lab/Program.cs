using System.Diagnostics;
using System.Text;
using MemoryPack;
using MemoryPack.Compression;

// 攻击面实测：手造字节喂给 MemoryPack 读取器，记录每种"伪造"的结局（异常类型 / 分配量 / 耗时）。
// 用法：AttackLab list | probe <名字> | deep <深度> | gpb-deep <深度> | vt-stack | vt-dump | deep-control
// 每个探针由 run_probes.py 放在独立子进程里跑（进程堆上限 512 MB），崩溃或卡死只影响子进程。

switch (args.Length > 0 ? args[0] : "list")
{
    case "list":
        foreach (var p in Probes.All) Console.WriteLine(p.Name);
        break;
    case "probe":
        Probes.Run(args[1]);
        break;
    case "deep":
        B.Measure<Node>(B.NodePayload(int.Parse(args[1])));
        break;
    case "gpb-deep":
        GpbDeep(int.Parse(args[1]));
        break;
    case "vt-stack":
        try { MemoryPackSerializer.Deserialize<ChatVt[]>(Probes.VtNegSkip()); Console.WriteLine("no exception"); }
        catch (Exception e) { Console.WriteLine(e); }
        break;
    case "vt-dump":
        var dumpVt = MemoryPackSerializer.Serialize(new ChatVt { Id = 1, Sender = 2, Text = "A", Items = [7], Pos = [1.5] });
        Console.WriteLine("vt      " + Convert.ToHexString(dumpVt));
        Console.WriteLine("negskip " + Convert.ToHexString(Probes.VtNegSkip()));
        break;
    case "deep-control":
        var tree = new Node { Id = 0, Children = [new Node { Id = 1, Children = [new Node { Id = 2 }] }] };
        var wire = MemoryPackSerializer.Serialize(tree);
        var hand = B.NodePayload(3);
        var back = MemoryPackSerializer.Deserialize<Node>(hand)!;
        Console.WriteLine($"wire identical={wire.AsSpan().SequenceEqual(hand)} ids={back.Id}/{back.Children![0].Id}/{back.Children[0].Children![0].Id} leaf null={back.Children[0].Children[0].Children is null}");
        break;
    default:
        throw new ArgumentException("unknown mode");
}

// ---------- 对照组：Google.Protobuf 的递归消息 ----------
// 手搓嵌套包直接喂给解析器（官方序列化器写深嵌套时自己会递归溢出，不能用它造包）
static void GpbDeep(int depth)
{
    var bytes = GpbNodePayload(depth);
    long before = GC.GetAllocatedBytesForCurrentThread();
    var sw = Stopwatch.StartNew();
    string outcome, note = "";
    try
    {
        var back = AttackLab.Gpb.Node.Parser.ParseFrom(bytes);
        int levels = 1;
        for (var cur = back; cur.Children.Count > 0; cur = cur.Children[0]) levels++;
        outcome = $"decoded depth={levels}";
    }
    catch (Exception e)
    {
        outcome = "threw " + e.GetType().Name;
        note = B.First(e.Message);
    }
    sw.Stop();
    Console.WriteLine($"RESULT	{bytes.Length}	{outcome}	{GC.GetAllocatedBytesForCurrentThread() - before}	{sw.Elapsed.TotalMilliseconds:F1}	{note}");
}

// Node 的 protobuf 线格式：[0x08 id][0x12 长度 varint][内层...]；自底向上算长度，再自顶向下写，全程不递归
static byte[] GpbNodePayload(int depth)
{
    var lens = new int[depth];
    lens[depth - 1] = 2;
    for (int i = depth - 2; i >= 0; i--) lens[i] = 3 + B.VarIntLen((uint)lens[i + 1]) + lens[i + 1];
    var b = new byte[lens[0]];
    int o = 0;
    for (int i = 0; i < depth - 1; i++)
    {
        b[o++] = 0x08;
        b[o++] = (byte)(i & 0x7F);
        b[o++] = 0x12;
        o += B.WriteVarInt(b, o, (uint)lens[i + 1]);
    }
    b[o++] = 0x08;
    b[o++] = 0x00;
    return b;
}

// ---------- 类型：普通协议形状 + 几个带特定特性的形状 ----------

[MemoryPackable]
public partial class Chat
{
    public int Id { get; set; }
    public long Sender { get; set; }
    public string? Text { get; set; }
    public List<int>? Items { get; set; }
    public double[] Pos { get; set; } = Array.Empty<double>();
}

[MemoryPackable(GenerateType.VersionTolerant, SerializeLayout.Sequential)]
public partial class ChatVt
{
    public int Id { get; set; }
    public long Sender { get; set; }
    public string? Text { get; set; }
    public List<int>? Items { get; set; }
    public double[] Pos { get; set; } = Array.Empty<double>();
}

[MemoryPackable]
public partial class Extra
{
    public string?[]? Names { get; set; }
    public Dog?[]? Pets { get; set; }
    public int[,]? Grid { get; set; }
    public byte[]? Blob { get; set; }
}

[MemoryPackable]
public partial class WithBrotli
{
    [BrotliFormatter] public byte[]? Blob { get; set; }
    [BrotliStringFormatter] public string? Note { get; set; }
}

[MemoryPackable]
public partial class Stat
{
    public Season Season { get; set; }
    public double Hp { get; set; }
    public int Count { get; set; }
}

public enum Season { Spring, Summer, Autumn, Winter }

[MemoryPackable]
[MemoryPackUnion(0, typeof(Dog))]
[MemoryPackUnion(1, typeof(Cat))]
public abstract partial class Animal { }

[MemoryPackable]
public partial class Dog : Animal { public int Age { get; set; } }

[MemoryPackable]
public partial class Cat : Animal { public string? Name { get; set; } }

// 成员是 System.Type：线格式里唯一会带类型名的地方
[MemoryPackable]
public partial class TypeHolder { public Type? T { get; set; } }

// 自己包含自己的类型（树形）
[MemoryPackable]
public partial class Node
{
    public int Id { get; set; }
    public List<Node>? Children { get; set; }
}

// ---------- 探针表 ----------

static class Probes
{
    public record Probe(string Name, string What, Func<byte[]> Build);

    // Chat 的线格式：[成员数=5][Id 4][Sender 8][Text 长度 4][Text utf16 提示 4][Text 字节][Items 数量 4][...][Pos 数量 4][...]
    const int TextLen = 13, ItemsCount = 22, PosCount = 30;

    public static readonly Probe[] All =
    [
        new("chat-valid", "control: well-formed Chat", Chat),
        new("chat-text-utf16-1g", "Text length field = 0x3FFFFFFF (claims 1G chars / 2 GB string)", () => B.Patch(Chat(), (TextLen, 0x3FFFFFFF))),
        new("chat-text-utf8-2g", "Text length field = int.MinValue (claims 2 GB of UTF-8)", () => B.Patch(Chat(), (TextLen, int.MinValue))),
        new("chat-text-utf8-2g-hint0", "Text length field = int.MinValue with utf16 hint 0 (2 GB GetString path)", () => ChatText(int.MinValue, 0, "A"u8.ToArray())),
        new("chat-text-utf8-short", "Text claims 2 UTF-8 bytes but 1 follows (fields after it shift by one byte)", () => ChatText(~2, 0, "A"u8.ToArray())),
        new("chat-items-2g", "Items count = int.MaxValue", () => B.Patch(Chat(), (ItemsCount, int.MaxValue))),
        new("chat-items-x4wrap", "Items count = 0x20000000 (count x 4 wraps to 0)", () => B.Patch(Chat(), (ItemsCount, 0x20000000))),
        new("chat-items-neg2", "Items count = -2", () => B.Patch(Chat(), (ItemsCount, -2))),
        new("chat-pos-x8wrap", "Pos count = 0x20000000 (count x 8 wraps to 0)", () => B.Patch(Chat(), (PosCount, 0x20000000))),
        new("chat-pos-2g", "Pos count = 0x7FFFFFF0", () => B.Patch(Chat(), (PosCount, 0x7FFFFFF0))),
        new("utf8-invalid-replace", "Text = invalid UTF-8 FF 41 80 42, utf16 hint = 0", () => ChatText(~4, 0, [0xFF, 0x41, 0x80, 0x42])),
        new("utf8-invalid-throw", "Text = invalid UTF-8 FF 41 80 42, utf16 hint = 2", () => ChatText(~4, 2, [0xFF, 0x41, 0x80, 0x42])),
        new("utf8-hint-60", "Text = 1 byte 'A' but utf16 hint says 60 chars", () => ChatText(~1, 60, "A"u8.ToArray())),
        new("utf8-hint-6x", "Text = 100000 bytes of 'A', utf16 hint = (remaining + 1) * 3 (max allowed)", () => ChatText(~100_000, (100_000 + 21) * 3, Enumerable.Repeat((byte)0x41, 100_000).ToArray())),
        new("utf8-nul", "Text = \"A\\0B;DROP\" (NUL inside)", () => ChatText(~8, 0, "A\0B;DROP"u8.ToArray())),
        new("extra-valid", "control: well-formed Extra", Extra),
        new("extra-names-2g", "string[] count = int.MaxValue", () => B.Patch(Extra(), (1, int.MaxValue))),
        new("extra-names-neg2", "string[] count = -2", () => B.Patch(Extra(), (1, -2))),
        new("extra-pets-8x", "Dog[100000] of nulls (1 byte each on the wire, 8 bytes each in memory)", () => B.Cat([4], B.I32(-1), B.I32(100_000), Enumerable.Repeat((byte)255, 100_000).ToArray(), B.I32(-1), B.I32(-1))),
        new("extra-grid-bogus-dims", "int[,] length 2 but dimensions 5000 x 5000 (allocate 100 MB, then validate)", () => B.Patch(Extra(), (24, 5000), (28, 5000))),
        new("extra-blob-2g", "byte[] count = 0x7FFFFFF0", () => B.Patch(Extra(), (44, 0x7FFFFFF0))),
        new("brotli-blob-128m", "Brotli byte[] claims 128 MB raw (= default limit), 4 bytes of junk", () => Brotli(128 * 1024 * 1024, 4, [0x1F, 0x8B, 0x02, 0x00], -1)),
        new("brotli-blob-over", "Brotli byte[] claims 128 MB + 1", () => Brotli(128 * 1024 * 1024 + 1, 4, [0x1F, 0x8B, 0x02, 0x00], -1)),
        new("brotli-note-64m", "Brotli string claims 64M chars (= 128 MB), no data", () => Brotli(0, 0, [], 64 * 1024 * 1024)),
        new("brotli-note-over", "Brotli string claims 64M + 1 chars", () => Brotli(0, 0, [], 64 * 1024 * 1024 + 1)),
        new("brotli-note-wrap", "Brotli string length 0x40000000 (x2 wraps)", () => Brotli(0, 0, [], 0x40000000)),
        new("stat-garbage", "enum 999999 / NaN / count -5", () => B.Cat([3], B.I32(999_999), BitConverter.GetBytes(double.NaN), B.I32(-5))),
        new("union-unknown-tag", "union tag 7 (not registered)", () => [7, 0]),
        new("union-tag0", "union tag 0 (Dog) with Age = 3", () => [0, 1, 3, 0, 0, 0]),
        new("type-member", "System.Type member naming a type the sender chose", () => TypeName("System.String, System.Private.CoreLib")),
        new("vt-valid", "control: well-formed ChatVt[]", () => MemoryPackSerializer.Serialize(new[] { new ChatVt { Id = 1, Text = "A" }, new ChatVt { Id = 2, Text = "B" } })),
        new("vt-neg-skip", "ChatVt[2]; element 0 has 2 extra members, first with length -1000000", VtNegSkip),
    ];

    public static void Run(string name)
    {
        var probe = All.First(p => p.Name == name);
        var bytes = probe.Build();
        Action<byte[]> run = name.Split('-')[0] switch
        {
            "chat" or "utf8" => b => B.Measure<Chat>(b, x => B.Note(x is null ? "null"
                : $"id={x.Id} text={(x.Text is null ? "null" : B.Ascii(x.Text))} items={x.Items?.Count.ToString() ?? "null"} pos={x.Pos?.Length.ToString() ?? "null"}")),
            "extra" => b => B.Measure<Extra>(b, x => B.Note(x is null ? "null"
                : $"names={x.Names?.Length.ToString() ?? "null"} pets={x.Pets?.Length.ToString() ?? "null"} grid={x.Grid?.Length.ToString() ?? "null"} blob={x.Blob?.Length.ToString() ?? "null"}")),
            "brotli" => b => B.Measure<WithBrotli>(b, x => B.Note(x is null ? "null"
                : $"blob={x.Blob?.Length.ToString() ?? "null"} note={x.Note?.Length.ToString() ?? "null"}")),
            "stat" => b => B.Measure<Stat>(b, x => B.Note(x is null ? "null" : $"season={(int)x.Season} hp={x.Hp} count={x.Count}")),
            "union" => b => B.Measure<Animal>(b, x => B.Note(x is null ? "null" : $"type={x.GetType().Name} age={(x as Dog)?.Age}")),
            "type" => b => B.Measure<TypeHolder>(b, x => B.Note(x?.T?.AssemblyQualifiedName ?? "null")),
            "vt" => b => B.Measure<ChatVt[]>(b, x => B.Note(x is null ? "null"
                : $"len={x.Length} e0={(x.Length > 0 ? (x[0] is null ? "null" : $"{x[0].Id}:{(x[0].Text is null ? "null" : B.Ascii(x[0].Text))}") : "n/a")}")),
            _ => throw new InvalidOperationException($"no runner for {name}"),
        };
        run(bytes);
    }

    static byte[] Chat() => B.Cat(
        [5], B.I32(1001), B.I32(7), B.I32(0),
        B.I32(~1), B.I32(1), "A"u8.ToArray(),
        B.I32(1), B.I32(7),
        B.I32(1), BitConverter.GetBytes(1.5));

    static byte[] ChatText(int lenField, int utf16, byte[] text) => B.Cat(
        [5], B.I32(1001), B.I32(7), B.I32(0),
        B.I32(lenField), B.I32(utf16), text,
        B.I32(1), B.I32(7),
        B.I32(1), BitConverter.GetBytes(1.5));

    // 偏移：Names 数量=1，字符串 "A" 在 5..13，null 元素在 14..17；Pets 数量=18、元素=22；
    // Grid 在 23：[对象头=3][维 i=24][维 j=28][元素总数=32][数据]；Blob 数量=44
    static byte[] Extra() => B.Cat(
        [4],
        B.I32(2), B.I32(~1), B.I32(1), "A"u8.ToArray(), B.I32(-1),
        B.I32(1), [255],
        [3], B.I32(1), B.I32(2), B.I32(2), B.I32(1), B.I32(2),
        B.I32(3), [1, 2, 3]);

    static byte[] Brotli(int blobRaw, int blobZip, byte[] blob, int note) => B.Cat([2], B.I32(blobRaw), B.I32(blobZip), blob, B.I32(note));

    // VT 线格式：[成员数][每个成员的字节长度(varint) ...][成员数据...]；多出来的成员按长度跳过。
    // 0x82 = varint 的 Int32 类型码（-126），后面跟 4 字节原值；-1000000 是合法 int32，但作为"跳过长度"是负数。
    static byte[] TypeName(string name)
    {
        var bytes = System.Text.Encoding.UTF8.GetBytes(name);
        return B.Cat([1], B.I32(~bytes.Length), B.I32(bytes.Length), bytes);
    }

    public static byte[] VtNegSkip()
    {
        var v = MemoryPackSerializer.Serialize(new ChatVt { Id = 1, Sender = 2, Text = "A", Items = [7], Pos = [1.5] });
        int o = 1;
        for (int i = 0; i < v[0]; i++) o += VarIntSize(v[o]);
        return B.Cat(B.I32(2), [(byte)(v[0] + 2)], v[1..o], [0x82], B.I32(-1_000_000), [0], v[o..], v);
    }

    static int VarIntSize(byte typeCode)
    {
        sbyte t = unchecked((sbyte)typeCode);
        if (t >= -120) return 1;
        return t switch { -121 or -122 => 2, -123 or -124 => 3, -125 or -126 => 5, _ => 9 };
    }
}

// ---------- 工具 ----------

static class B
{
    [ThreadStatic] static string? note;

    public static void Note(string s) => note = s;

    public static byte[] I32(int v) => BitConverter.GetBytes(v);

    public static byte[] Cat(params byte[][] parts)
    {
        int n = 0;
        foreach (var p in parts) n += p.Length;
        var b = new byte[n];
        int o = 0;
        foreach (var p in parts)
        {
            p.CopyTo(b, o);
            o += p.Length;
        }
        return b;
    }

    public static byte[] Patch(byte[] src, params (int Offset, int Value)[] patches)
    {
        var b = (byte[])src.Clone();
        foreach (var (offset, value) in patches) BitConverter.GetBytes(value).CopyTo(b, offset);
        return b;
    }

    // 只输出 ASCII：不可打印字符按 \uXXXX 转义；顺带统计 'S' 和 NUL 的个数
    public static string Ascii(string s, int max = 40)
    {
        var sb = new StringBuilder();
        int marker = 0, nul = 0;
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (i < max) sb.Append(c is >= (char)0x20 and < (char)0x7F ? c : $"\\u{(int)c:X4}");
            if (c == 'S') marker++;
            if (c == '\0') nul++;
        }
        return $"{sb}|len={s.Length}|'S'={marker}|nul={nul}";
    }

    public static void Measure<T>(byte[] payload, Action<T?>? inspect = null)
    {
        note = null;
        long before = GC.GetAllocatedBytesForCurrentThread();
        var sw = Stopwatch.StartNew();
        string outcome;
        try
        {
            var v = MemoryPackSerializer.Deserialize<T>(payload);
            outcome = v is null ? "returned null" : "decoded";
            if (inspect != null)
            {
                try { inspect(v); }
                catch (Exception e) { note = "inspect: " + e.GetType().Name; }
            }
        }
        catch (Exception e)
        {
            outcome = "threw " + e.GetType().Name;
            note = First(e.Message);
        }
        sw.Stop();
        long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
        Console.WriteLine($"RESULT\t{payload.Length}\t{outcome}\t{alloc}\t{sw.Elapsed.TotalMilliseconds:F1}\t{note ?? ""}");
    }

    public static string First(string s)
    {
        int i = s.IndexOf('\n');
        var t = i < 0 ? s : s[..i];
        return t.Length > 110 ? t[..110] : t;
    }

    public static int VarIntLen(uint value)
    {
        int n = 1;
        while (value >= 0x80) { n++; value >>= 7; }
        return n;
    }

    public static int WriteVarInt(byte[] b, int o, uint value)
    {
        int start = o;
        while (value >= 0x80)
        {
            b[o++] = (byte)(value | 0x80);
            value >>= 7;
        }
        b[o++] = (byte)value;
        return o - start;
    }

    // 手造 depth 层嵌套：每层 [2][Id 4][Children 数量 4]，叶子那一层的 Children 为 -1(null)
    public static byte[] NodePayload(int depth)
    {
        var b = new byte[9 * depth];
        int o = 0;
        for (int i = 0; i < depth; i++)
        {
            b[o++] = 2;
            BitConverter.GetBytes(i).CopyTo(b, o);
            o += 4;
            BitConverter.GetBytes(i == depth - 1 ? -1 : 1).CopyTo(b, o);
            o += 4;
        }
        return b;
    }
}
