using System.Collections.Immutable;

namespace Aix.Cmd;

// 保存一次扫描得到的命令树及其对应的程序集集合标识。
internal sealed class CommandCatalog(Guid version, IReadOnlyDictionary<string, CommandInfo> roots)
{
    // 生成这份命令清单的程序集集合标识。
    internal Guid Version { get; } = version;

    // 按名称查找根命令，不区分大小写。
    internal ImmutableDictionary<string, CommandInfo> Roots { get; } =
        roots.ToImmutableDictionary(StringComparer.OrdinalIgnoreCase);
}
