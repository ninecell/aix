using System.Collections.Immutable;

namespace Aix.Cmd;

internal sealed record CommandCatalog(Guid Version, ImmutableDictionary<string, CommandInfo> Roots);

// 每个进程启动时发布完整的命令清单。只保存描述，不持有业务程序集里的类型和实例。
public static class Commands
{
    private static CommandCatalog _current = new(Guid.Empty,
        ImmutableDictionary.Create<string, CommandInfo>(StringComparer.OrdinalIgnoreCase));

    internal static CommandCatalog Current => Volatile.Read(ref _current);

    public static IReadOnlyDictionary<string, CommandInfo> All => Current.Roots;

    public static CommandInfo? Get(string name)
    {
        return All.GetValueOrDefault(name);
    }

    internal static CommandCatalog Publish(Dictionary<string, CommandInfo> roots, Guid version)
    {
        var commands = roots.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase);
        var catalog = new CommandCatalog(version, commands);
        Volatile.Write(ref _current, catalog);
        return catalog;
    }
}
