using System.Text;

namespace SerBench;

// 体积表：每种消息形状按字节数从小到大排一遍。所有格式编码的是同一份样本（Sample），没有自定义包头。
public static class Sizes
{
    public static void Run()
    {
        Directory.CreateDirectory("results");

        var md = new StringBuilder();
        md.AppendLine("# Payload size in bytes (same sample data, no framing header)");
        md.AppendLine();
        foreach (var shape in Registry.ShapeList)
        {
            var rows = Registry.All.Where(c => c.Shape == shape).OrderBy(c => c.Size).ToList();
            var min = rows[0].Size;
            md.AppendLine($"## {shape}  (sample: {Describe(shape)})");
            md.AppendLine();
            md.AppendLine("| Codec | Bytes | vs smallest |");
            md.AppendLine("|---|---:|---:|");
            foreach (var r in rows)
                md.AppendLine($"| {r.Name} | {r.Size} | {(double)r.Size / min:F2}x (+{r.Size - min}) |");
            md.AppendLine();
        }

        var csv = new StringBuilder("shape,codec,bytes\n");
        foreach (var c in Registry.All) csv.AppendLine($"{c.Shape},{c.Name},{c.Size}");

        File.WriteAllText("results/sizes.md", md.ToString());
        File.WriteAllText("results/sizes.csv", csv.ToString());
        Console.WriteLine(md.ToString());
    }

    private static string Describe(string shape) => shape switch
    {
        "Move" => "one move packet: id + 3 coords + yaw + seq",
        "Aoi" => $"{Sample.AoiCount} entities: id/type/x/y/z/hp each",
        "Chat" => "uid + 4-char CJK name + 37-char mixed text (93 bytes) + time + channel",
        "Bag" => $"{Sample.BagCount} items: uid/cfg/count/level/quality",
        "Rank" => $"{Sample.RankCount} entries: rank/name/score/avatar",
        "Map" => $"{Sample.MapCount} int tiles, values 0..65535",
        _ => shape,
    };
}
