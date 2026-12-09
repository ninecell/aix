using Aix.Cmd;

namespace Aix.Cli.Runtime;

internal static partial class Discover
{
    // 自加载和部署扫描可能找到同一条命令：同一身份留第一份，不同身份同名则报错。
    internal static void MergeRoots(Dictionary<string, CommandInfo> roots, IEnumerable<CommandInfo> incoming)
    {
        foreach (var cmd in incoming)
        {
            if (roots.TryAdd(cmd.Name, cmd)) continue;
            var first = roots[cmd.Name];
            if (!first.Equals(cmd))
                throw new Exception(DuplicateMessage((cmd.Name, cmd.Classname), (first.Name, first.Classname), null));
        }
    }
}
