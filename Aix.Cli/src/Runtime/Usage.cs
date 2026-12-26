using Aix.Cmd;

namespace Aix.Cli.Runtime;

// 单条命令的用法页:help <command> 与用法错的兜底输出共用同一份格式,
// 内容全部来自扫描世界的 CommandInfo(只有字符串)。
// 只拼文本、不碰输出流:谁拿到文本往哪写自己决定(help 走 stdout,报错兜底走 stderr)。
// 程序名(Usage 行与 Options 节头里 command path 前面那个词)由调用方给:本类库不认死是哪个程序
internal static class Usage
{
    public static string Build(CommandInfo cmd, string program,
        IReadOnlyDictionary<string, CommandInfo>? commands = null)
    {
        var path = PathForUsage(cmd, commands);
        var def = cmd.Actions.FirstOrDefault(a => a.Default);
        var named = cmd.Actions.Where(a => !a.Default).ToArray();
        var lines = CommandSyntax(cmd, $"Usage: {program} {path}", def, named);

        if (cmd.Desc != "") lines.Add(cmd.Desc);
        // 默认动作没有动作词；混合节点单列说明，独占叶节点则沿用命令摘要的位置。
        if (def is not null && def.Desc != "")
        {
            if (!cmd.IsSole) lines.Add($"Default: {def.Desc}");
            else if (def.Desc != cmd.Desc) lines.Add(def.Desc);
        }

        // 子命令与动作两节共用一列宽(描述起点上下对齐):全表最宽 + 两格空隙,
        // 垫宽按显示列算(CJK/全角占 2 列),中英文混排不错位
        var nameWidth = cmd.Children.Select(s => s.Name)
            .Concat(named.Select(a => a.Name))
            .Select(Display.Width).DefaultIfEmpty().Max() + 2;

        // 分组节点先列子命令;不带动作的分组节点(纯 static 容器)没有 Actions 节
        if (cmd.Children.Count > 0)
        {
            lines.Add(null);
            lines.Add("Sub Commands:");
            lines.AddRange(cmd.Children.Select(s => Row(s.Name, s.Desc, nameWidth)));
        }

        if (named.Length > 0)
        {
            lines.Add(null);
            lines.Add("Actions:");
            lines.AddRange(named.Select(a => Row(a.Name, a.Desc, nameWidth)));
        }

        // 选项挂在动作身上(方法参数),有参数的动作各给一段;
        // 单动作命令没有"哪个动作的选项"可消歧,节头直接 Options:
        foreach (var a in cmd.Actions.Where(a => a.Args.Count > 0))
        {
            lines.Add(null);
            lines.Add(cmd.Actions.Count == 1
                ? "Options:"
                : $"Options for '{program} {ActionPath(path, a)}':");
            lines.AddRange(OptionLines(a));
        }

        return string.Join(Environment.NewLine, lines);
    }

    // 一条动作的用法页:help <command> <action> 的产出(如 aix help server start)。整页只说这一个动作:
    // Usage 行直接落到动作,选项节不带 "for ..." 前缀
    public static string Build(CommandInfo cmd, ActionInfo action, string program,
        IReadOnlyDictionary<string, CommandInfo>? commands = null)
    {
        var path = PathForUsage(cmd, commands);
        var lines = new List<string?> { $"Usage: {program} {ActionPath(path, action)} {TailSyntax(action.Raw)}" };
        if (action.Desc != "") lines.Add(action.Desc);

        if (action.Args.Count <= 0) return string.Join(Environment.NewLine, lines);
        lines.Add(null);
        lines.Add("Options:");
        lines.AddRange(OptionLines(action));

        return string.Join(Environment.NewLine, lines);
    }

    private static string ActionPath(string path, ActionInfo action) =>
        action.Default ? path : $"{path} {action.Name}";

    private static string PathForUsage(CommandInfo cmd, IReadOnlyDictionary<string, CommandInfo>? commands)
    {
        var space = cmd.Path.IndexOf(' ');
        if (space < 0 || commands?.GetValueOrDefault(cmd.Path[..space]) is not { ForwardChildren: true } root)
            return cmd.Path;
        return $"{root.Name} --node=<node>{cmd.Path[space..]}";
    }

    private static List<string?> CommandSyntax(CommandInfo cmd, string prefix, ActionInfo? def, ActionInfo[] named)
    {
        var lines = new List<string?>();
        if (def is not null) lines.Add($"{prefix} {TailSyntax(def.Raw)}");
        // 子命令可能还有下一级、动作或原样尾参；不能用本层的动作语法描述它。
        if (cmd.Children.Count > 0 && !cmd.ForwardChildren) lines.Add($"{prefix} <sub command> ...");
        if (named.Length == 0) return lines;

        if (named.Any(a => a.Raw))
        {
            foreach (var action in named)
                lines.Add($"{prefix} {action.Name} {TailSyntax(action.Raw)}");
        }
        else lines.Add($"{prefix} <action> [options]");
        return lines;
    }

    private static string TailSyntax(bool raw)
    {
        return raw ? "[arguments...]" : "[options]";
    }

    // 一行两列:两格缩进 + 左列垫到全表列宽;右列为空时左侧不再垫尾随空格
    public static string Row(string cell, string rest, int width)
    {
        return rest == "" ? $"  {cell}" : $"  {Display.Pad(cell, width)}{rest}";
    }

    // 一个动作的选项行:左列 --选项名,列宽 = 最宽 + 两格空隙
    private static List<string> OptionLines(ActionInfo a)
    {
        // 先把每行的左列/右列拼好,量宽和渲染用同一份字符串,不会量的是一套写的是另一套
        var rows = a.Args
            .Select(p => (Left: $"--{p.Name}", Right: $"{p.Desc} ({p.Type}, {Tail(p)})"))
            .ToList();

        var width = rows.Max(r => Display.Width(r.Left)) + 2;
        return [.. rows.Select(r => Row(r.Left, r.Right, width))];
    }

    // 选项尾注:必填/可选/默认值;数组可重复给值(没给 = 空数组,天然可选)
    private static string Tail(ArgInfo p)
    {
        if (p.Required) return "required";
        if (p.Repeatable) return "optional, repeatable";
        return p.Default == "" ? "optional" : $"default: {p.Default}";
    }
}
