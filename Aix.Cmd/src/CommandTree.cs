using System.Collections;
using System.Collections.Frozen;
using Aix.Cmd.Runtime;

namespace Aix.Cmd;

// 表示一组同级命令。执行时从这一层开始匹配，不能退回上级命令。
public sealed class CommandTree : IReadOnlyList<CommandInfo>, IDisposable
{
    // 没有子命令的节点共用一棵空树。
    public static CommandTree Empty { get; } = new([]);

    // 按名称排序以保持帮助页的显示顺序，查找时使用不区分大小写的索引。
    private readonly CommandInfo[] _items;
    private readonly FrozenDictionary<string, CommandInfo> _names;

    // 只有进程根树在空输入时默认执行 help。
    internal bool IsRoot { get; }

    internal CommandTree(IEnumerable<CommandInfo> commands, bool isRoot = false)
    {
        IsRoot = isRoot;
        _items = [.. commands.OrderBy(c => c.Name, StringComparer.Ordinal)];
        _names = _items.ToFrozenDictionary(c => c.Name, StringComparer.OrdinalIgnoreCase);
    }

    // 本层的命令数，不包含更深层的子命令。
    public int Count => _items.Length;

    // 按显示顺序取得本层的命令声明。
    public CommandInfo this[int index] => _items[index];

    // 按名称查询本层的命令声明，未找到时返回 null。
    public CommandInfo? Get(string name) => _names.GetValueOrDefault(name);

    // 从本层开始解析完整路径，执行选定的动作并返回退出码。
    internal Task<int> Execute(CommandContext ctx) => CommandRunner.Execute(this, ctx);

    // 遍历本层的全部命令。
    public IEnumerator<CommandInfo> GetEnumerator() => _items.AsEnumerable().GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    // 根树由启动入口释放。子树仅为只读视图，不负责进程登记。
    public void Dispose()
    {
        if (IsRoot) Commands.Release(this);
    }
}
