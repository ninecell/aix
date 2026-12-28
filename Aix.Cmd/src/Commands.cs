using Aix.Alc;
using Aix.Cmd.Runtime;

namespace Aix.Cmd;

// 管理进程共用的命令树。只保留命令描述，不保存宿主或节点装载计划。
public static class Commands
{
    private static readonly Lock Gate = new();
    private static CommandTree? _root;

    // 启动时扫描一次，返回完整的命令树。扫描失败不会登记部分结果。
    internal static CommandTree Scan(Assemblies assemblies)
    {
        lock (Gate)
        {
            if (_root is not null) throw new InvalidOperationException("Commands already initialized");
            var tree = CommandDiscover.Scan(assemblies);
            Volatile.Write(ref _root, tree);
            return tree;
        }
    }

    // 取得指定根命令的子树，不包含根命令自己的动作。找不到入口时拒绝执行。
    public static CommandTree Get(string name) => GetInfo(name)?.Children
        ?? throw new InvalidOperationException($"{name} commands are not available");

    // 按名称查询根命令的声明，不区分大小写。未找到时返回 null。
    public static CommandInfo? GetInfo(string name) => Root.Get(name);

    // 返回全部根命令的声明。
    public static IEnumerable<CommandInfo> All() => Root.Select(command => command);

    private static CommandTree Root => Volatile.Read(ref _root)
        ?? throw new InvalidOperationException("Commands are not initialized");

    // 结束本次运行，只移除启动时登记的那棵树。
    internal static void Release(CommandTree tree) => Interlocked.CompareExchange(ref _root, null, tree);
}
