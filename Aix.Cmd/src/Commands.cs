using Aix.Alc;
using Aix.Cmd.Runtime;

namespace Aix.Cmd;

// 管理进程共用的命令树，提供根命令和子命令查询。
// 注意：登记命令树之前或释放之后，查询会抛出 InvalidOperationException。
public static class Commands
{
    private static readonly Lock Gate = new();
    private static CommandTree? _root;

    // 扫描指定程序集集合，登记并返回完整的命令树。
    // 注意：扫描失败不会登记部分结果。已有命令树时，必须先释放它才能重新扫描。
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

    // 按根命令名取得子树，便于从下一级开始查询或执行命令。
    // 注意：子树不包含根命令自身的动作。根命令不存在时抛出异常，没有子命令时返回空树。
    public static CommandTree Get(string name) => GetInfo(name)?.Children
        ?? throw new InvalidOperationException($"{name} commands are not available");

    // 按名称查询根命令的声明，不区分大小写。未找到时返回 null。
    public static CommandInfo? GetInfo(string name) => Root.Get(name);

    // 按名称顺序列出当前登记的根命令，不展开子命令。
    public static IEnumerable<CommandInfo> All() => Root.Select(command => command);

    private static CommandTree Root => Volatile.Read(ref _root)
        ?? throw new InvalidOperationException("Commands are not initialized");

    // 仅当指定的树仍是当前命令树时，取消它的登记。
    internal static void Release(CommandTree tree) => Interlocked.CompareExchange(ref _root, null, tree);
}
