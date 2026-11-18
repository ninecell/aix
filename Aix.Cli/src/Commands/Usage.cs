using Aix.Cli.Core;

namespace Aix.Cli.Commands;

// 单条命令的用法页:aix help <command> 与用法错的兜底输出共用同一份格式,
// 内容全部来自扫描世界的 CommandInfo(只有字符串)。
// 只拼文本、不碰输出流:谁拿到文本往哪写自己决定(help 走 stdout,报错兜底走 stderr)
internal static class Usage
{
    public static string Build(CommandInfo cmd)
    {
        // Usage 行的下一个词:叶子命令是动作;分组节点可能是子命令也可能是动作,两边都写
        var next = cmd.Subs.Count == 0
            ? "<action>"
            : cmd.Actions.Count > 0
                ? "<sub command or action>"
                : "<sub command>";
        var lines = new List<string?> { $"Usage: aix {cmd.Path} {next} [options]" };
        if (cmd.Desc != "") lines.Add(cmd.Desc);

        // 子命令与动作两节共用一列宽(描述起点上下对齐):全表最宽 + 两格空隙,
        // 垫宽按显示列算(CJK/全角占 2 列),中英文混排不错位
        var nameWidth = cmd.Subs.Select(s => s.Name)
            .Concat(cmd.Actions.Select(a => a.Name))
            .Max(Display.Width) + 2;

        // 分组节点先列子命令;不带动作的分组节点(纯 static 容器)没有 Actions 节
        if (cmd.Subs.Count > 0)
        {
            lines.Add(null);
            lines.Add("Sub Commands:");
            foreach (var s in cmd.Subs)
                lines.Add(Row(s.Name, s.Desc, nameWidth));
        }

        if (cmd.Actions.Count > 0)
        {
            lines.Add(null);
            lines.Add("Actions:");
            foreach (var a in cmd.Actions)
                lines.Add(Row(a.Name, a.Desc, nameWidth));
        }

        // 选项挂在动作身上(方法参数),有参数的动作各给一段
        foreach (var a in cmd.Actions.Where(a => a.Args.Count > 0 || a.Words is not null))
        {
            lines.Add(null);
            lines.Add($"Options for 'aix {cmd.Path} {a.Name}':");
            foreach (var line in OptionLines(a)) lines.Add(line);
        }

        return string.Join(Environment.NewLine, lines);
    }

    // 一行两列:两格缩进 + 左列垫到全表列宽;右列为空时左侧不再垫尾随空格
    public static string Row(string cell, string rest, int width)
    {
        return rest == "" ? $"  {cell}" : $"  {Display.Pad(cell, width)}{rest}";
    }

    // 一个动作的选项行:--选项名 与 <裸词名...> 同列对齐,列宽 = 两者最宽 + 两格空隙
    private static List<string> OptionLines(ActionInfo a)
    {
        // 先把每行的左列/右列拼好,量宽和渲染用同一份字符串,不会量的是一套写的是另一套
        var rows = a.Args
            .Select(p => (Left: $"--{p.Name}", Right: $"{p.Desc} ({p.Type}, {Tail(p)})"))
            .ToList();
        if (a.Words is { } w)
            rows.Add(($"<{w.Name}...>", $"{w.Desc} (trailing words)"));

        var width = rows.Max(r => Display.Width(r.Left)) + 2;
        return rows.Select(r => Row(r.Left, r.Right, width)).ToList();
    }

    // 选项尾注:必填/可选/默认值
    private static string Tail(ArgInfo p)
    {
        return p.Required ? "required" : p.Default == "" ? "optional" : $"default: {p.Default}";
    }
}
