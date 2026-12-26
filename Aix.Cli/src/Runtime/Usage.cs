using Aix.Cmd;

namespace Aix.Cli.Runtime;

// 生成命令和动作的用法说明。
// 说明：帮助页和用法错误共用同一格式，只生成文本，不直接写入输出流。
internal static class Usage
{
    // 生成指定命令的完整用法页，包括子命令、动作和选项。
    public static string Build(CommandInfo cmd, string program,
        IReadOnlyDictionary<string, CommandInfo>? commands = null)
    {
        var path = PathForUsage(cmd, commands);
        var def = cmd.Actions.FirstOrDefault(a => a.Default);
        var named = cmd.Actions.Where(a => !a.Default).ToArray();
        var lines = CommandSyntax(cmd, $"Usage: {program} {path}", def, named);

        if (cmd.Desc != "") lines.Add(cmd.Desc);
        // 默认动作无需输入方法名。只有默认动作且没有子命令时，其说明可直接作为命令摘要。
        if (def is not null && def.Desc != "")
        {
            if (!cmd.IsSole) lines.Add($"Default: {def.Desc}");
            else if (def.Desc != cmd.Desc) lines.Add(def.Desc);
        }

        // 按显示宽度对齐子命令和动作的说明，中英文混排时仍保留两列间距。
        var nameWidth = cmd.Children.Select(s => s.Name)
            .Concat(named.Select(a => a.Name))
            .Select(Display.Width).DefaultIfEmpty().Max() + 2;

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

        // 多个动作可能有不同的选项，需在标题中标出各自的调用路径。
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

    // 生成单个动作的用法页，只列出该动作的说明和选项。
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

    // 生成动作的调用路径，默认动作沿用命令路径。
    private static string ActionPath(string path, ActionInfo action) =>
        action.Default ? path : $"{path} {action.Name}";

    // 生成用法页中显示的命令路径。
    // 说明：根命令转发子命令时，在根命令后标出目标节点参数。
    private static string PathForUsage(CommandInfo cmd, IReadOnlyDictionary<string, CommandInfo>? commands)
    {
        var space = cmd.Path.IndexOf(' ');
        if (space < 0 || commands?.GetValueOrDefault(cmd.Path[..space]) is not { ForwardChildren: true } root)
            return cmd.Path;
        return $"{root.Name} --node=<node>{cmd.Path[space..]}";
    }

    // 列出当前命令可用的默认动作、子命令和具名动作的调用格式。
    private static List<string?> CommandSyntax(CommandInfo cmd, string prefix, ActionInfo? def, ActionInfo[] named)
    {
        var lines = new List<string?>();
        if (def is not null) lines.Add($"{prefix} {TailSyntax(def.Raw)}");
        // 子命令可能还有下一级或自行解析参数，不能套用本级动作的语法。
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

    // 根据动作接收参数的方式选择参数占位符。
    private static string TailSyntax(bool raw)
    {
        return raw ? "[arguments...]" : "[options]";
    }

    // 生成一行两列的帮助文本，右列为空时不补尾随空格。
    public static string Row(string cell, string rest, int width)
    {
        return rest == "" ? $"  {cell}" : $"  {Display.Pad(cell, width)}{rest}";
    }

    // 生成一个动作的选项列表，按选项名的显示宽度对齐说明。
    private static List<string> OptionLines(ActionInfo a)
    {
        // 计算列宽与输出时使用相同文本，确保宽度包含选项前缀。
        var rows = a.Args
            .Select(p => (Left: $"--{p.Name}", Right: $"{p.Desc} ({p.Type}, {Tail(p)})"))
            .ToList();

        var width = rows.Max(r => Display.Width(r.Left)) + 2;
        return [.. rows.Select(r => Row(r.Left, r.Right, width))];
    }

    // 生成选项的必填、可选、可重复或默认值说明。
    private static string Tail(ArgInfo p)
    {
        if (p.Required) return "required";
        if (p.Repeatable) return "optional, repeatable";
        return p.Default == "" ? "optional" : $"default: {p.Default}";
    }
}
