using System.Reflection;
using System.Reflection.PortableExecutable;
using Aix.Alc;
using Aix.Cli.Core;
using Aix.Cli.Runtime;

namespace Aix.Cli.Commands;

// 找出给定程序集中所有标注了 [Command] 注解的命令

public static partial class Discover
{
    // 递归扫部署目录:进不去的目录(权限)跳过而不是整个扫描报废;不限属性,隐藏的 dll 也算数
    private static readonly EnumerationOptions ScanOptions = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.None
    };

    // 从给定 dir 中扫描所有 dll 并获取 [Command] 列表
    public static Dictionary<string, CommandInfo> Scan(string dir)
    {
        var appRoot = AppContext.BaseDirectory;
        // 使用完整的文件列表，为 MLC 构建 resolver
        var pool = AssemblyFiles(dir, appRoot).Concat(Defaults.FrameworkDlls());
        using var loader = new MetadataLoadContext(new PathAssemblyResolver(pool));

        var commands = new Dictionary<string, CommandInfo>();
        // 扫描分两段:exe 旁目录住着工具自己(help/version),扫挂了就该报错退场;
        foreach (var file in AssemblyFiles(appRoot)) ReadCommand(loader, file, commands);

        try
        {
            foreach (var file in AssemblyFiles(dir))
                ReadCommand(loader, file, commands);
        }
        catch (Exception e)
        {
            Logger.WriteError($"aix: command scan failed in '{dir}': {e.Message}");
        }

        return BuildTree(commands);
    }

    private static HashSet<string> AssemblyFiles(params string[] dirs)
    {
        var found = new HashSet<string>();
        foreach (var dir in dirs)
            found.UnionWith(Directory.GetFiles(dir, "*.dll", ScanOptions));
        return found;
    }

    private static void ReadCommand(MetadataLoadContext mlc, string file, in Dictionary<string, CommandInfo> commands)
    {
        using var fs = File.OpenRead(file);
        using var pe = new PEReader(fs);
        // 没有 metadata 的可能是 native dll
        if (!pe.HasMetadata) return;

        var asm = mlc.LoadFromStream(fs);
        foreach (var type in asm.GetTypes())
        {
            var cmd = Resolve(type, file);
            if (cmd == null) continue;

            // 收集表按类型 FullName 键:BuildTree 拿 ParentType(也是 FullName)在这查父。
            // 不同程序集撞同一个类名 = 有一条命令会无声消失,当场报错点名两条 dll
            //(同一程序集的再一份拷贝在候选登记时已按程序集名去重,到不了这里)
            if (commands.TryGetValue(cmd.Classname, out var dup))
                throw new Exception($"command class '{cmd.Classname}' found in both '{dup.Dll}' and '{cmd.Dll}'");

            commands.Add(cmd.Classname, cmd);
        }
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
                        $"duplicate command '{node.Name}' found in {node.Classname} and {roots[node.Name].Classname}");
                continue;
            }

            if (!commands.TryGetValue(parentType, out var parent))
                throw new Exception(
                    $"command '{node.Name}' ({node.Classname}): parent type '{parentType}' is not a scanned command");

            if (parent.Subs.Any(s => string.Equals(s.Name, node.Name, noCase)))
                throw new Exception(
                    $"duplicate sub command '{node.Name}' under '{parent.Name}' ({node.Classname})");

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
                $"command parent cycle involving: {string.Join(", ", lost.Select(n => n.Classname))}");
        return roots;
    }

    private static void Walk(HashSet<CommandInfo> seen, CommandInfo node, string parentPath)
    {
        seen.Add(node);
        node.Path = parentPath == "" ? node.Name : $"{parentPath} {node.Name}";
        if (node.Actions.Count == 0 && node.Subs.Count == 0)
            throw new Exception(
                $"command '{node.Path}' ({node.Classname}) has no [Action] method and no sub command");
        foreach (var sub in node.Subs) Walk(seen, sub, node.Path);
    }
}
