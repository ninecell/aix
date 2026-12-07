using System.Diagnostics;
using System.Text;

namespace SerBench;

// sproto 交叉核对：sproto-Csharp 编出的样本字节交给参考实现（cloudwu/sproto，Lua 调 C core）解码并重新编码，
// 再回到 sproto-Csharp 解码比对样本。回答三个问题：
//   1. 参考实现读不读得懂 sproto-Csharp 的字节（互通性）
//   2. 两边各自编码同一份数据，字节数是否相同、是否逐字节相同（体积表里的 sproto 数字是不是格式本身的数字）
//   3. 同一份原样字节，两边的 pack（0 压缩）结果是否逐字节相同
// 用法：SerBench sp-xcheck [lua 可执行文件路径]；参考实现源码目录、C core 的编译方法见 README。
public static class SpCross
{
    private const string Dir = "results/sp-xcheck";
    private const string Upstream = "ext/sproto-lua-upstream";
    private const string Build = "ext/sproto-lua-build";
    private const string Title = "# sproto cross-check: sproto-Csharp vs the reference implementation (cloudwu/sproto)";

    // 原样编码的 codec key / pack 后的 codec key / 参考实现 schema 里的类型名（tools/sp-xcheck.lua）
    private static readonly (string Raw, string Packed, string Type)[] Cases =
    [
        ("Move:sproto", "Move:sproto/packed", "Move"),
        ("Move:sproto/fixed-int", "Move:sproto/fixed-int packed", "MoveFix"),
        ("Aoi:sproto", "Aoi:sproto/packed", "Aoi"),
        ("Aoi:sproto/fixed-int", "Aoi:sproto/fixed-int packed", "AoiFix"),
        ("Chat:sproto", "Chat:sproto/packed", "Chat"),
        ("Bag:sproto", "Bag:sproto/packed", "Bag"),
        ("Rank:sproto", "Rank:sproto/packed", "Rank"),
        ("Map:sproto", "Map:sproto/packed", "Map"),
    ];

    // 返回 false = 没得到"全部一致"的结论（lua 没跑起来 / 有格子不是 ok/yes / 中途异常），Program 据此给非 0 退出码
    public static bool Run(string lua)
    {
        try
        {
            return Check(lua);
        }
        catch (InvalidOperationException e)
        {
            // 参考实现那边没跑起来（lua 找不到、版本不对、超时、没写 xcheck.txt）：原因写进结果文件、返回 false，
            // 上一次成功的结果不能留在 results/sp-xcheck.md 里充数
            WriteFailure(lua, "The reference side did not run, nothing was checked.", e.Message);
            return false;
        }
        catch (Exception e)
        {
            // SerBench 自己出的错同样覆盖掉旧结果，别让旧的"全部一致"冒充本次结论
            WriteFailure(lua, "sp-xcheck failed before producing a result.", $"{e.GetType().Name}: {e.Message}");
            return false;
        }
    }

    private static bool Check(string lua)
    {
        Directory.CreateDirectory(Dir);
        DumpSamples();
        DeleteStaleOutputs();

        var reference = RunLua(lua);

        var md = NewReport();
        md.AppendLine($"Reference = cloudwu/sproto: Lua files from {Upstream} @ {reference.Commit}; C core built from pinned commit {CoreCommit()} into {Build}/sproto/core.dll (see tools/build-sproto-xcheck-deps.cmd why it is pinned).");
        md.AppendLine($"Lua interpreter: {lua}");
        md.AppendLine("'reference bytes' = the reference decodes the sproto-Csharp bytes and encodes the result again.");
        md.AppendLine("'C# reads reference bytes' = sproto-Csharp decodes the reference's bytes and the result is compared with the sample.");
        md.AppendLine("'packed identical' = the reference's sproto.pack of the same sproto-Csharp bytes vs the sproto-Csharp packed sample.");
        md.AppendLine();
        md.AppendLine("| Type | sproto-Csharp bytes | reference bytes | bytes identical | reference reads C# bytes | C# reads reference bytes | packed identical |");
        md.AppendLine("|---|---:|---:|---|---|---|---|");
        var allOk = true;
        foreach (var (raw, packed, type) in Cases)
            allOk &= AppendRow(md, raw, packed, type, reference.Verdicts);
        md.AppendLine();
        md.AppendLine(allOk
            ? $"Result: all {Cases.Length} types identical in both directions and after pack."
            : "Result: **at least one cell above is not ok/yes**.");
        WriteReport(md);
        return allOk;
    }

    private static void DumpSamples()
    {
        foreach (var (raw, _, type) in Cases)
            File.WriteAllBytes(Path.Combine(Dir, type + ".cs.bin"), Registry.Find(raw).SampleBytes);
    }

    // 先删上一次的参考实现输出：Lua 侧某个类型失败时不会留下旧文件充数
    private static void DeleteStaleOutputs()
    {
        File.Delete(Path.Combine(Dir, "xcheck.txt"));
        foreach (var (_, _, type) in Cases)
        {
            File.Delete(Path.Combine(Dir, type + ".lua.bin"));
            File.Delete(Path.Combine(Dir, type + ".lua.packed.bin"));
        }
    }

    private static StringBuilder NewReport()
    {
        var md = new StringBuilder();
        md.AppendLine(Title);
        md.AppendLine($"Generated {DateTime.Now:yyyy-MM-dd HH:mm} (local time).");
        md.AppendLine();
        return md;
    }

    private static void WriteReport(StringBuilder md)
    {
        File.WriteAllText("results/sp-xcheck.md", md.ToString());
        Console.WriteLine(md);
    }

    private static void WriteFailure(string lua, string headline, string error)
    {
        var md = NewReport();
        md.AppendLine($"**{headline}** Lua interpreter: {lua}");
        md.AppendLine("```");
        md.AppendLine(error.TrimEnd());
        md.AppendLine("```");
        WriteReport(md);
    }

    private sealed record Reference(string Commit, Dictionary<string, string> Verdicts);

    private static Reference RunLua(string lua)
    {
        using var p = StartLua(lua);
        var (stdout, stderr) = WaitLua(p);
        if (p.ExitCode != 0)
            throw new InvalidOperationException($"lua exit code {p.ExitCode}\n{stdout}\n{stderr}");
        Console.WriteLine(stdout.TrimEnd());
        return new Reference(UpstreamCommit(), ReadVerdicts(stdout, stderr));
    }

    private static Process StartLua(string lua)
    {
        try
        {
            return Process.Start(new ProcessStartInfo(lua, $"\"tools/sp-xcheck.lua\" \"{Upstream}\" \"{Build}\" \"{Dir}\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            })!;
        }
        catch (System.ComponentModel.Win32Exception e)
        {
            // 不用 e.Message：那是操作系统按自己的语言给的文本
            throw new InvalidOperationException($"cannot start lua '{lua}' (win32 error {e.NativeErrorCode})", e);
        }
    }

    private static (string Stdout, string Stderr) WaitLua(Process p)
    {
        // 两根管道都得一边写一边读：lua 写满任何一根都会卡住，先 ReadToEnd 再 WaitForExit 的话超时就永远轮不到
        var stdout = p.StandardOutput.ReadToEndAsync();
        var stderr = p.StandardError.ReadToEndAsync();
        if (!p.WaitForExit(60_000))
        {
            try { p.Kill(entireProcessTree: true); } catch { /* best effort */ }
            // Kill 没杀掉时管道不会关，直接取 .Result 会卡死，所以只等一小会儿
            var tail = Task.WhenAll(stdout, stderr).Wait(5_000) ? stdout.Result + stderr.Result : "(lua output not available: lua still running)";
            throw new InvalidOperationException($"lua did not finish in 60 s\n{tail}");
        }
        // 进程已退出，管道随之关闭，这里不会再等
        return (stdout.Result, stderr.Result);
    }

    private static Dictionary<string, string> ReadVerdicts(string stdout, string stderr)
    {
        var file = Path.Combine(Dir, "xcheck.txt");
        if (!File.Exists(file))
            throw new InvalidOperationException($"lua finished but wrote no {file}\n{stdout}\n{stderr}");
        var verdicts = new Dictionary<string, string>();
        foreach (var line in File.ReadLines(file))
        {
            var parts = line.Split('\t', 2);
            if (parts.Length == 2) verdicts[parts[0]] = parts[1];
        }
        return verdicts;
    }

    // C core 是从哪个提交编出来的（tools/build-sproto-xcheck-deps.cmd 写在 src/COMMIT.txt），只为了写进报告
    private static string CoreCommit()
    {
        try
        {
            var text = File.ReadAllText(Path.Combine(Build, "src", "COMMIT.txt")).Trim();
            return text.Length > 0 ? text : "unknown";
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return "unknown (ext/sproto-lua-build/src/COMMIT.txt missing)";
        }
    }

    // 参考实现 Lua 文件的版本，git 不在就拿不到
    private static string UpstreamCommit()
    {
        try
        {
            var psi = new ProcessStartInfo("git", $"-C {Upstream} rev-parse --short HEAD")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
            };
            using var p = Process.Start(psi)!;
            var stdout = p.StandardOutput.ReadToEndAsync();
            p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(10_000)) return "unknown commit";
            var output = stdout.Result.Trim();
            return p.ExitCode == 0 && output.Length > 0 ? output : "unknown commit";
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return "unknown commit";
        }
    }

    // 写一行，返回这一行是否全部通过；参考实现那边没成功的类型，后面三格一律写 -
    private static bool AppendRow(StringBuilder md, string raw, string packed, string type, Dictionary<string, string> verdicts)
    {
        var cs = File.ReadAllBytes(Path.Combine(Dir, type + ".cs.bin"));
        var verdict = verdicts.TryGetValue(type, out var v) ? OneLine(v) : "not run";
        if (verdict != "ok")
        {
            // 错误文本放进代码跨度：路径里的下划线之类不会被当成 markdown 标记
            md.AppendLine($"| {type} | {cs.Length} | - | - | `{verdict}` | - | - |");
            return false;
        }

        var re = File.ReadAllBytes(Path.Combine(Dir, type + ".lua.bin"));
        var rePacked = File.ReadAllBytes(Path.Combine(Dir, type + ".lua.packed.bin"));
        var rawSame = cs.AsSpan().SequenceEqual(re);
        var (backOk, backCell) = ReadBack(raw, re);
        var packedSame = Registry.Find(packed).SampleBytes.AsSpan().SequenceEqual(rePacked);
        md.AppendLine($"| {type} | {cs.Length} | {re.Length} | {(rawSame ? "yes" : "**no**")} | ok | {backCell} | {(packedSame ? "yes" : "**no**")} |");
        return rawSame && backOk && packedSame;
    }

    // 错误文本压成一行（xcheck.txt 按行、按 tab 解析），表格里的竖线转义
    private static string OneLine(string text) =>
        string.Join(' ', text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)).Replace("|", "\\|");

    // 参考实现的字节回到 sproto-Csharp 解一遍再和样本比；sproto-Csharp 拒收时把异常类型写进格子，不让整个核对崩掉
    private static (bool Ok, string Cell) ReadBack(string raw, byte[] bytes)
    {
        var codec = Registry.Find(raw);
        try
        {
            var back = codec.DecodeObject(bytes);
            return back != null && codec.IsSample(back) ? (true, "ok") : (false, "**MISMATCH**");
        }
        catch (Exception e)
        {
            return (false, $"**throws {e.GetType().Name}**");
        }
    }
}
