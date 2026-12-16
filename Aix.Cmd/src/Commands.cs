using System.Collections.Immutable;

namespace Aix.Cmd;

// 每个进程启动时发布完整的命令清单。只保存描述，不持有业务程序集里的类型和实例。
public static class Commands
{
    private static ImmutableDictionary<string, CommandInfo> _all =
        ImmutableDictionary.Create<string, CommandInfo>(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyDictionary<string, CommandInfo> All => Volatile.Read(ref _all);

    public static CommandInfo? Get(string name)
    {
        return All.GetValueOrDefault(name);
    }

    internal static void Publish(Dictionary<string, CommandInfo> roots)
    {
        var commands = roots.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase);
        Volatile.Write(ref _all, commands);
    }
}
