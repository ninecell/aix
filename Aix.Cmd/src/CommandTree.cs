using System.Collections;
using System.Collections.Frozen;
using Aix.Cmd.Runtime;

namespace Aix.Cmd;

// 表示一组同级命令及其各自的子命令。
public sealed class CommandTree : IReadOnlyList<CommandInfo>, IDisposable
{
    // 没有子命令的节点共用一棵空树。
    public static CommandTree Empty { get; } = new([]);

    // 按名称排序的同级命令，顺序与帮助页一致。
    private readonly CommandInfo[] _items;
    private readonly FrozenDictionary<string, CommandInfo> _names;

    // 是否为包含全部根命令的命令树。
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

    // 在本层按名称查找命令，不区分大小写，未找到时返回 null。
    public CommandInfo? Get(string name)
    {
        return _names.GetValueOrDefault(name);
    }

    // 从本层开始匹配命令路径，执行选定的动作并返回退出码。
    // 注意：子树不查找上级命令，也不接受空输入。只有从根命令开始匹配时，空输入才表示 help。
    // 主要是为了适配 Aix.Hosting > AdminConsole 模块的 "独立执行 admin 子命令" 的需求。
    internal Task<int> Execute(CommandContext ctx)
    {
        return CommandRunner.Execute(this, ctx);
    }

    // 遍历本层的全部命令。
    public IEnumerator<CommandInfo> GetEnumerator()
    {
        return _items.AsEnumerable().GetEnumerator();
    }

    IEnumerator IEnumerable.GetEnumerator()
    {
        return GetEnumerator();
    }

    // 取消当前根命令树在进程中的登记。
    // 说明：释放子树或重复释放旧的根命令树不会影响当前登记。
    public void Dispose()
    {
        if (IsRoot) Commands.Release(this);
    }
}
