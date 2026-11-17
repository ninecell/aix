namespace Aix.Cli.Commands;

// 单条命令的用法页:aix help <command> 与用法错的兜底输出共用同一份格式,
// 内容全部来自扫描世界的 CommandInfo(只有字符串)。
// 只拼文本、不碰输出流:谁拿到文本往哪写自己决定(help 走 stdout,报错兜底走 stderr)
internal static class Usage
{
    public static string Build(CommandInfo cmd)
    {
        var lines = new List<string?> { $"Usage: aix {cmd.Name} <action> [options]" };
        if (cmd.Desc != "") lines.Add(cmd.Desc);
        lines.Add(null);
        lines.Add("Actions:");
        foreach (var a in cmd.Actions)
            lines.Add($"  {a.Name,-10}{a.Desc}");

        // 选项挂在动作身上(方法参数),有参数的动作各给一段
        foreach (var a in cmd.Actions.Where(a => a.Args.Count > 0 || a.Words is not null))
        {
            lines.Add(null);
            lines.Add($"Options for 'aix {cmd.Name} {a.Name}':");
            foreach (var p in a.Args)
                lines.Add(OptionLine(p));
            // 末参 string[] 的口子也标出来:动作词之后剩下的裸词全进它。
            // 列宽与 OptionLine 的 --{name,-12} 对齐(< + 9 + ...> = 2+12)
            if (a.Words is { } w)
                lines.Add($"  <{w.Name,-9}...>{w.Desc} (trailing words)");
        }

        return string.Join(Environment.NewLine, lines);
    }

    // 选项一行:--node  节点名 (string, required) / (int, default: 3600) / (string, optional)
    private static string OptionLine(ArgInfo p)
    {
        var tail = p.Required ? "required" : p.Default == "" ? "optional" : $"default: {p.Default}";
        return $"  --{p.Name,-12}{p.Desc} ({p.Type}, {tail})";
    }
}
