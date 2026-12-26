using System.Collections.Immutable;

namespace Aix.Cmd;

// 保存一组根命令及其对应的扫描版本。
internal sealed record CommandCatalog(Guid Version, ImmutableDictionary<string, CommandInfo> Roots);

// 提供当前进程已发布的根命令。
// 说明：命令表只保存描述，不持有命令类型或实例。
public static class Commands
{
    private static CommandCatalog _current = new(Guid.Empty,
        ImmutableDictionary.Create<string, CommandInfo>(StringComparer.OrdinalIgnoreCase));

    // 当前发布的命令表及其版本。
    internal static CommandCatalog Current => Volatile.Read(ref _current);

    // 当前可用的全部根命令。
    public static IReadOnlyDictionary<string, CommandInfo> All => Current.Roots;

    // 按名称查找根命令，不区分大小写。未找到时返回 null。
    public static CommandInfo? Get(string name)
    {
        return All.GetValueOrDefault(name);
    }

    // 将根命令和扫描版本一起发布，替换原有命令表。
    internal static CommandCatalog Publish(Dictionary<string, CommandInfo> roots, Guid version)
    {
        var commands = roots.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase);
        var catalog = new CommandCatalog(version, commands);
        Volatile.Write(ref _current, catalog);
        return catalog;
    }
}
