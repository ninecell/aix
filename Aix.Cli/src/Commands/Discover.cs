using System.Reflection;
using Aix.Alc;
using Aix.Cli.Core;

namespace Aix.Cli.Commands;

// 找出给定程序集中所有标注了 [Command] 注解的命令

public static partial class Discover
{
    // 从 files 列表中获取 [Command] 列表
    public static Dictionary<string, CommandInfo> Scan()
    {
        var files = Registry.Files;
        // 使用 MetadataLoadContext 的原因在于:
        // [Command] 是开放给业务系统自行扩展的命令接口
        // 在扫描所有 [Command] 时为了避免业务侧的 dll 也被 Default ALC 加载从而导致在热更时无法释放
        // 在扫描的时候,就不能使用常规的 AssemblyLoadContext 来加载程序集 只能用 MetadataLoadContext
        //
        // PathAssemblyResolver 必须使用全量(含业务侧 + .NET 框架侧) 的所有 dll 路径，原因在于:
        // MetadataLoadContext 被刻意做成与外界隔绝：它解析程序集名字时只问手里这个 resolver，
        // 不落盘搜索、不借 Default ALC 里已加载的东西，名字不在 resolver 的字典里 = 解析直接失败
        // 当我们业务系统中使用了 .NET 框架中的模块(几乎是必然的)，MLC 要获取这些模块的信息时
        // 就必须知道去哪里加载这些模块，所以必须传完整的路径清单
        var pool = files.Concat(Registry.DotnetFrameworkDlls());
        using var mlc = new MetadataLoadContext(new PathAssemblyResolver(pool));

        var commands = new Dictionary<string, CommandInfo>();
        // pool 是"名字→文件"的解析字典,喂给 resolver 用;扫描清单就是上面那份 dlls
        foreach (var f in files)
        {
            var asm = mlc.LoadFromAssemblyPath(f);
            foreach (var type in asm.GetTypes())
            {
                var cmd = Resolve(type, f);
                if (cmd == null) continue;

                // 收集表按类型 FullName 键:BuildTree 拿 ParentType(也是 FullName)在这查父。
                // 不同程序集撞同一个类名 = 有一条命令会无声消失,当场报错点名两条 dll
                //(同一程序集的再一份拷贝在候选登记时已按程序集名去重,到不了这里)
                if (commands.TryGetValue(cmd.TypeName, out var dup))
                    throw new Exception(
                        $"command type '{cmd.TypeName}' found in both '{dup.Dll}' and '{cmd.Dll}'");

                commands.Add(cmd.TypeName, cmd);
            }
        }

        return BuildTree(commands);
    }


    // 构建 command tree:
    // 每个节点沿 ParentType 挂到父节点的 Subs 下,查孤儿/环/兄弟重名/与父动作撞名,回填完整路径;
    // 返回根命令表——子命令不出现在根表里,住父节点的 Subs
    internal static Dictionary<string, CommandInfo> BuildTree(Dictionary<string, CommandInfo> commands)
    {
        const StringComparison noCase = StringComparison.OrdinalIgnoreCase;
        // 根表按忽略大小写建键:命令名匹配全库一个口径(命令/子命令/动作/选项都不区分)。
        // 连带效果:仅大小写不同的两个名字在这里直接撞键报重名
        var roots = new Dictionary<string, CommandInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var node in commands.Values)
        {
            if (node.ParentType is not { } parentType)
            {
                // 根级同名不同类 = 真重名(同类在收集侧已按 FullName 去重);大小写不同也算
                if (!roots.TryAdd(node.Name, node))
                    throw new Exception(
                        $"duplicate command '{node.Name}' found in {node.TypeName} and {roots[node.Name].TypeName}");
                continue;
            }

            if (!commands.TryGetValue(parentType, out var parent))
                throw new Exception(
                    $"command '{node.Name}' ({node.TypeName}): parent type '{parentType}' is not a scanned command");

            if (parent.Subs.Any(s => string.Equals(s.Name, node.Name, noCase)))
                throw new Exception(
                    $"duplicate sub command '{node.Name}' under '{parent.Name}' ({node.TypeName})");

            // 子命令名与父命令自己的动作名撞车:运行期下一个词没法分辨指谁,扫描期就报
            if (parent.Actions.Any(a => string.Equals(a.Name, node.Name, noCase)))
                throw new Exception(
                    $"sub command '{node.Name}' conflicts with action '{node.Name}' of command '{parent.Name}'");

            parent.Subs.Add(node);
        }

        // 子命令排序与动作一致:无论谁显示,顺序都是定的
        foreach (var node in commands.Values)
            node.Subs.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));

        // 从根走一遍:回填路径、查"既无动作又无子命令"的空节点。
        // 孤儿在上面已拦,挂完后还有节点走不到 = 父链成环
        var seen = new HashSet<CommandInfo>();
        foreach (var root in roots.Values) Walk(seen, root, "");

        var lost = commands.Values.Where(n => !seen.Contains(n)).ToList();
        if (lost.Count > 0)
            throw new Exception(
                $"command parent cycle involving: {string.Join(", ", lost.Select(n => n.TypeName))}");
        return roots;
    }

    private static void Walk(HashSet<CommandInfo> seen, CommandInfo node, string parentPath)
    {
        seen.Add(node);
        node.Path = parentPath == "" ? node.Name : $"{parentPath} {node.Name}";
        if (node.Actions.Count == 0 && node.Subs.Count == 0)
            throw new Exception(
                $"command '{node.Path}' ({node.TypeName}) has no [Action] method and no sub command");
        foreach (var sub in node.Subs) Walk(seen, sub, node.Path);
    }
}
