using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace SerBench;

// 稳定性测试：把坏字节喂给解码器，看它是"干净地抛异常"，还是会崩进程、会卡死、会按攻击者给的数字分配内存。
// 每个编解码器跑在独立子进程里：StackOverflow / AccessViolation 这类杀进程的问题和卡死，父进程都观测得到。

public static class Fuzz
{
    private const int Mutations = 10_000;        // 翻位 / 换字节 / 随机垃圾 三阶段各自的探测次数
    private const int MaxProbes = 512;           // 构造长度攻击：每种攻击串最多探测这么多个偏移
    private const int ChildTimeoutMs = 180_000;
    private const int ParallelChildren = 6;
    private static readonly string Dir = Path.Combine("results", "fuzz");

    private static readonly (string Name, byte[] Bytes)[] Attacks =
    [
        ("int32-max", [0xFF, 0xFF, 0xFF, 0x7F]),          // MemoryPack / sproto 的 4 字节长度前缀
        ("int32-min", [0x00, 0x00, 0x00, 0x80]),
        ("varint-2G", [0xFF, 0xFF, 0xFF, 0xFF, 0x07]),    // protobuf 的 varint 长度
    ];

    private static readonly string[] Dangerous = ["AccessViolationException", "OutOfMemoryException", "StackOverflowException"];

    // ---------------- 父进程 ----------------

    public static void Parent(string[] keys, bool run = true)
    {
        Directory.CreateDirectory(Dir);
        var codecs = keys.Length == 0 ? Registry.All : keys.Select(Registry.Find).ToArray();

        // 只重出汇总时沿用上次落盘的子进程结局（status.txt），文件不在就当没跑
        IReadOnlyDictionary<string, string> statuses = run ? RunChildren(codecs) : LoadStatuses();
        var text = BuildReport(codecs, statuses);

        // 带 key 跑子集时写到单独文件，不覆盖全量汇总
        var file = Path.Combine(Dir, keys.Length == 0 ? "summary.md" : "summary-subset.md");
        File.WriteAllText(file, text);
        Console.WriteLine(text);
    }

    private static IReadOnlyDictionary<string, string> RunChildren(ICodec[] codecs)
    {
        // 先删旧结果：子进程若在写文件前就崩了，汇总会读到上一次的旧数据
        foreach (var c in codecs) File.Delete(Path.Combine(Dir, Safe(c.Key) + ".txt"));

        var statuses = new ConcurrentDictionary<string, string>();
        Parallel.ForEach(codecs, new ParallelOptions { MaxDegreeOfParallelism = ParallelChildren }, c =>
        {
            Console.WriteLine($"[fuzz] start {c.Key}");
            statuses[c.Key] = RunChildOrRecord(c.Key);
            Console.WriteLine($"[fuzz] done  {c.Key}: {statuses[c.Key]}");
        });

        // 子进程的结局落盘，只重出汇总（fuzz-summary）时还能看到；跑子集时只更新子集那几行，别把其他编解码器的记录冲掉
        var saved = LoadStatuses();
        foreach (var c in codecs) saved[c.Key] = statuses[c.Key];
        File.WriteAllLines(Path.Combine(Dir, "status.txt"), saved.Select(kv => $"{kv.Key}\t{kv.Value}"));
        return statuses;
    }

    private static Dictionary<string, string> LoadStatuses()
    {
        var statuses = new Dictionary<string, string>();
        var path = Path.Combine(Dir, "status.txt");
        if (!File.Exists(path)) return statuses;
        foreach (var line in File.ReadLines(path))
        {
            var parts = line.Split('\t', 2);
            if (parts.Length == 2) statuses[parts[0]] = parts[1];
        }
        return statuses;
    }

    // 子进程起不来之类的异常只记到这一个编解码器头上：直接抛出去会让 Parallel 整个展开，其他编解码器的结果一起丢
    private static string RunChildOrRecord(string key)
    {
        try
        {
            return RunChild(key);
        }
        catch (Exception e)
        {
            return $"CRASH (could not run: {e.GetType().Name}: {e.Message})";
        }
    }

    private static string RunChild(string key)
    {
        var exe = Environment.ProcessPath!;
        var dll = typeof(Fuzz).Assembly.Location;
        string args = Path.GetFileNameWithoutExtension(exe).Equals("dotnet", StringComparison.OrdinalIgnoreCase)
            ? $"\"{dll}\" fuzz-child \"{key}\""
            : $"fuzz-child \"{key}\"";

        var psi = new ProcessStartInfo(exe, args)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Environment.CurrentDirectory,
        };
        using var p = Process.Start(psi)!;
        var last = "";
        DataReceivedEventHandler onLine = (_, e) => { if (e.Data is not null) Interlocked.Exchange(ref last, e.Data); };
        p.OutputDataReceived += onLine;
        p.ErrorDataReceived += onLine;
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();

        if (!p.WaitForExit(ChildTimeoutMs))
        {
            try { p.Kill(entireProcessTree: true); } catch { /* best effort */ }
            return $"HANG (killed after {ChildTimeoutMs / 1000}s, last progress: {last})";
        }
        p.WaitForExit();   // 带超时的重载返回后异步读管道可能还没收完，再等一次拿全最后一行
        if (p.ExitCode != 0)
            return $"CRASH (exit code 0x{p.ExitCode:X}, last line: {last})";
        return "ok";
    }

    // 一个编解码器的结果：子进程结局 + 文件完整性 + 每阶段的分类计数 / 分配 / 耗时
    private sealed record Result(string Key, int Size, string Status, bool Complete, Dictionary<string, PhaseStat> Phases);

    private static readonly string[] PhaseOrder = ["truncate", "bitflip", "replace", "garbage", "crafted"];

    private sealed class PhaseStat
    {
        public int Probes;
        public Dictionary<string, int> Classes = [];
        public long MaxAlloc;
        public int Over1Mb;
        public string WorstAlloc = "";
        public double MaxMs;
        public string WorstMs = "";
    }

    private static Result ReadResult(ICodec c, IReadOnlyDictionary<string, string> statuses)
    {
        var status = statuses.TryGetValue(c.Key, out var s) ? s : "not run in this invocation";
        var phases = new Dictionary<string, PhaseStat>();
        var path = Path.Combine(Dir, Safe(c.Key) + ".txt");
        var complete = false;
        if (File.Exists(path))
        {
            string? last = null;
            foreach (var raw in File.ReadLines(path))
            {
                ParseLine(raw, phases);
                last = raw;
            }
            complete = last == "DONE";
        }
        return new Result(c.Key, c.Size, status, complete, phases);
    }

    // 子进程三种行，格式都是"标签 阶段 数值... 探针标签"，探针标签本身可能带空格（"bit 39"），所以先切前两段，再按固定段数切数值，最后一段整段当标签：
    //   R 阶段 类名 计数
    //   A 阶段 探测数 最大分配字节数 超1MB次数 最大分配那个探针的标签
    //   T 阶段 最大毫秒数 最慢那个探针的标签
    // 坏行跳过：汇总模式就是为了重读落盘文件，不能被一行坏数据打断
    private static void ParseLine(string raw, Dictionary<string, PhaseStat> phases)
    {
        var inv = CultureInfo.InvariantCulture;
        var head = raw.Split(' ', 3);
        if (head.Length < 3) return;
        switch (head[0])
        {
            case "R" when head[2].Split(' ') is [var cls, var n] && int.TryParse(n, NumberStyles.Integer, inv, out var count):
                Stat(phases, head[1]).Classes[cls] = count;
                break;
            case "A" when head[2].Split(' ', 4) is [var probes, var maxAlloc, var over1Mb, var worstAlloc]
                         && int.TryParse(probes, NumberStyles.Integer, inv, out var p) && long.TryParse(maxAlloc, NumberStyles.Integer, inv, out var max)
                         && int.TryParse(over1Mb, NumberStyles.Integer, inv, out var over):
                var a = Stat(phases, head[1]);
                (a.Probes, a.MaxAlloc, a.Over1Mb, a.WorstAlloc) = (p, max, over, worstAlloc);
                break;
            case "T" when head[2].Split(' ', 2) is [var maxMs, var worstMs] && double.TryParse(maxMs, NumberStyles.Float, inv, out var ms):
                var t = Stat(phases, head[1]);
                (t.MaxMs, t.WorstMs) = (ms, worstMs);
                break;
        }
    }

    private static PhaseStat Stat(Dictionary<string, PhaseStat> phases, string phase) =>
        phases.TryGetValue(phase, out var st) ? st : phases[phase] = new PhaseStat();

    private static string BuildReport(ICodec[] codecs, IReadOnlyDictionary<string, string> statuses)
    {
        var md = new StringBuilder();
        md.AppendLine("# Fuzz / robustness results");
        md.AppendLine();
        md.AppendLine($"Each codec runs in its own child process, {ParallelChildren} children in parallel; the 'Max ms' column is order-of-magnitude only.");
        md.AppendLine("Outcome classes: exception type name = decoder threw; ok-same / ok-diff = decoder returned an object (same as / different from the sample); null = decoder returned null without throwing.");
        md.AppendLine();

        var flags = new List<string>();
        foreach (var c in codecs)
            AppendSection(md, ReadResult(c, statuses), flags);

        md.AppendLine("## Red flags");
        md.AppendLine();
        md.AppendLine(flags.Count == 0 ? "none" : string.Join(Environment.NewLine, flags.Select(f => "- " + f)));
        md.AppendLine();
        return md.ToString();
    }

    private static void AppendSection(StringBuilder md, Result r, List<string> flags)
    {
        md.AppendLine($"## {r.Key}  ({r.Size} B)  child: **{r.Status}**, result file: **{(r.Complete ? "complete" : "missing or incomplete (no DONE marker)")}**");
        md.AppendLine();
        md.AppendLine("| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |");
        md.AppendLine("|---|---:|---|---:|---:|---:|");

        if (!r.Complete) flags.Add($"{r.Key}: result file missing or incomplete (child crashed, was killed, or has not been run)");
        if (r.Status is not "ok" and not "not run in this invocation") flags.Add($"{r.Key}: child {r.Status}");

        foreach (var phase in PhaseOrder)
        {
            if (!r.Phases.TryGetValue(phase, out var st)) continue;
            var outcomes = string.Join(", ", st.Classes.OrderByDescending(k => k.Value).Select(k => $"{k.Key}={k.Value}"));
            md.AppendLine($"| {phase} | {st.Probes} | {outcomes} | {Fmt(st.MaxAlloc)} | {st.MaxMs:F2} | {st.Over1Mb}/{st.Probes} |");

            var dangerous = st.Classes.Keys.Where(k => Dangerous.Contains(k)).ToList();
            if (dangerous.Count > 0)
                flags.Add($"{r.Key} / {phase}: dangerous exception type: {string.Join(",", dangerous)}");

            // 单字节改动就让解码器分配上 MB 级内存 = 可被恶意包利用，任何阶段都要点名
            if (st.Over1Mb > 0)
                flags.Add($"{r.Key} / {phase}: {st.Over1Mb}/{st.Probes} probes allocated >1MB, max {Fmt(st.MaxAlloc)} at '{st.WorstAlloc}'; max {st.MaxMs:F1} ms at '{st.WorstMs}'");

            if (st.Classes.TryGetValue("null", out var nulls))
                flags.Add($"{r.Key} / {phase}: {nulls} probes returned null instead of throwing (caller sees a null object)");
        }
        md.AppendLine();
    }

    // ---------------- 子进程 ----------------

    public static void Child(string key)
    {
        var c = Registry.Find(key);
        var payload = c.SampleBytes;
        var len = payload.Length;
        var rnd = new Random(777);
        Directory.CreateDirectory(Dir);
        using var w = new StreamWriter(Path.Combine(Dir, Safe(key) + ".txt")) { AutoFlush = true };

        var classes = new Dictionary<string, Dictionary<string, int>>();
        var allocs = new Dictionary<string, (int probes, long maxAlloc, int over1Mb, string worstAlloc, double maxMs, string worstMs)>();

        void Probe(string phase, byte[] data, string tag)
        {
            long a0 = GC.GetTotalAllocatedBytes(true);
            var sw = Stopwatch.StartNew();
            string? cls = null;
            object? o = null;
            try { o = c.DecodeObject(data); }
            catch (Exception e) { cls = e.GetType().Name; }
            sw.Stop();
            long alloc = GC.GetTotalAllocatedBytes(true) - a0;
            // 计时和分配只量解码本身；下面的逐字段比对很贵（LINQ），不能算进去
            if (o != null)
            {
                try { cls = c.IsSample(o) ? "ok-same" : "ok-diff"; }
                catch { cls = "ok-diff"; }   // 解出来的对象字段为 null 之类：解码器没抛，照样算"解出了不同的值"
            }
            cls ??= "null";   // 解码器没抛异常却给了 null：调用方拿到的是空对象

            if (!classes.TryGetValue(phase, out var d)) classes[phase] = d = [];
            d[cls] = d.TryGetValue(cls, out var n) ? n + 1 : 1;

            var v = allocs.TryGetValue(phase, out var x) ? x : (0, 0, 0, "", 0, "");
            allocs[phase] = (v.probes + 1,
                Math.Max(v.maxAlloc, alloc), v.over1Mb + (alloc > 1_048_576 ? 1 : 0),
                alloc > v.maxAlloc ? tag : v.worstAlloc,
                Math.Max(v.maxMs, sw.Elapsed.TotalMilliseconds),
                sw.Elapsed.TotalMilliseconds > v.maxMs ? tag : v.worstMs);
        }

        void Progress(string phase, int i)
        {
            if (i % 256 == 0) Console.WriteLine($"P {phase} {i}");
        }

        // 1. 截断：每一个前缀长度都试
        for (int i = 0; i < len; i++)
        {
            Progress("truncate", i);
            Probe("truncate", payload[..i], $"prefix {i}");
        }

        // 2. 翻位
        for (int i = 0; i < Mutations; i++)
        {
            Progress("bitflip", i);
            var d = (byte[])payload.Clone();
            int pos = rnd.Next(len);
            d[pos] ^= (byte)(1 << rnd.Next(8));
            Probe("bitflip", d, $"bit {pos}");
        }

        // 3. 随机改一个字节
        for (int i = 0; i < Mutations; i++)
        {
            Progress("replace", i);
            var d = (byte[])payload.Clone();
            int pos = rnd.Next(len);
            d[pos] = (byte)rnd.Next(256);
            Probe("replace", d, $"byte {pos}");
        }

        // 4. 整段随机垃圾（长度 0 ~ 2 倍）
        for (int i = 0; i < Mutations; i++)
        {
            Progress("garbage", i);
            var d = new byte[rnd.Next(len * 2 + 1)];
            rnd.NextBytes(d);
            Probe("garbage", d, $"garbage {d.Length}");
        }

        // 5. 构造长度：把一个大数写进每一个可能的偏移，看解码器会不会先按这个数分配内存
        foreach (var (name, bytes) in Attacks)
        {
            int last = len - bytes.Length;
            if (last < 0) continue;
            int step = Math.Max(1, (last + MaxProbes - 1) / MaxProbes);
            for (int off = 0; off <= last; off += step)
            {
                Progress("crafted", off);
                var d = (byte[])payload.Clone();
                bytes.CopyTo(d, off);
                Probe("crafted", d, $"{name}@{off}");
            }
        }

        foreach (var (phase, d) in classes)
            foreach (var (cls, n) in d)
                w.WriteLine($"R {phase} {cls} {n}");
        foreach (var (phase, a) in allocs)
        {
            w.WriteLine($"A {phase} {a.probes} {a.maxAlloc} {a.over1Mb} {a.worstAlloc}");
            w.WriteLine($"T {phase} {a.maxMs.ToString("F2", CultureInfo.InvariantCulture)} {a.worstMs}");
        }
        w.WriteLine("DONE");
        Console.WriteLine("DONE");
    }

    private static string Safe(string key) => string.Join("_", key.Split(['/', ':', ' ', '-', '.']));

    private static string Fmt(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{(double)bytes / (1 << 30):F2} GB",
        >= 1 << 20 => $"{(double)bytes / (1 << 20):F2} MB",
        >= 1 << 10 => $"{(double)bytes / (1 << 10):F1} KB",
        _ => $"{bytes} B",
    };
}
