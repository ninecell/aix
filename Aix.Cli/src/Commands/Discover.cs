using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Aix.Alc;
using Aix.Cli.Core;
using Aix.Cli.Runtime;

namespace Aix.Cli.Commands;

// 找出给定程序集中所有标注了 [Command] 注解的命令

public static partial class Discover
{
    // 递归扫部署目录:进不去的目录(权限)跳过而不是整个扫描报废;不限属性,隐藏的 dll 也算数
    private static readonly EnumerationOptions Recurse = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.None
    };

    // 只看顶层(exe 旁目录用):部署根就是 exe 目录时,往下递归会把 libs/apps 里的业务 dll 也算成 aix 自己的
    private static readonly EnumerationOptions NoRecurse = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.None
    };

    // 文件路径的比较口径跟文件系统走:Windows 不分大小写,其余平台按区分处理
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    // 从给定 dir 中扫描所有 dll 并获取 [Command] 列表
    public static Dictionary<string, CommandInfo> Scan(string dir)
    {
        // 扫描分两段, 两段各用各的 MLC(解析池各管各的):
        // core: aix 自己的文件, 住着工具自己(help/version), 扫挂了就该报错退场。
        // 这一段的解析池只有 aix 自己的文件和框架件, 业务目录里的东西进不来, 也就坏不了内建命令
        //(共用一个池时, 业务目录里放一份别的版本的 mscorlib.dll, MLC 一构造就失败)
        var core = OwnFiles();
        var commands = new Dictionary<string, CommandInfo>();
        using (var loader = NewLoader(core))
        {
            foreach (var file in core) ReadOwnCommand(loader, file, commands);
        }

        var builtin = new Dictionary<string, CommandInfo>(commands);

        // basedir(apps): 住着业务命令, 扫挂了只降为警告, 内建命令照常能用。
        // 整段降级(目录读不了/解析池建不起来), 段内再逐个文件降级
        try
        {
            ReadApps(dir, core, commands);
        }
        catch (Exception e)
        {
            Logger.WriteError($"aix: command scan failed in '{dir}': {e.Message}");
        }

        return BuildTreeOrBuiltin(commands, builtin, dir);
    }

    // aix 自己的文件 = exe 旁目录顶层里、同时在 TPA 里的那些(TPA: aix.exe 启动时按自己的 deps.json 算好的清单)。
    // 部署根就是 exe 目录时, 顶层还可能放着业务 dll: 它们不在 TPA 里, 归第二段——
    // 放进第一段的话, 它们引用的 libs 里的件第一段的解析池看不到, 连内建命令一起报错
    private static HashSet<string> OwnFiles()
    {
        var tpa = Defaults.FrameworkDlls().Select(Path.GetFullPath).ToHashSet(PathComparer);
        return AssemblyFiles(AppContext.BaseDirectory, NoRecurse).Where(tpa.Contains).ToHashSet(PathComparer);
    }

    // 第一段出错就退场, 报错点名是哪个文件
    private static void ReadOwnCommand(MetadataLoadContext loader, string file, Dictionary<string, CommandInfo> commands)
    {
        try
        {
            ReadCommand(loader, file, commands);
        }
        catch (Exception e)
        {
            throw new Exception($"command scan failed in '{file}': {e.Message}", e);
        }
    }

    // 业务命令: 和 aix 自己的文件、TPA 里的文件同名的一律不读。dir 恰是(或包含)exe 旁目录时就是同一批文件,
    // 不跳过的话同一个 aix.dll 要扫两遍, 每条命令都报一次"命令类重复"; 业务目录里另一份同名件
    //(命令工程带出来的另一份构建的 aix.dll、某个包带进来的 mscorlib.dll)进了解析池, 解析器按名字把两份
    // 都装, 内容不同就报错, 整段业务命令跟着失败——运行时这些名字本来就只认 Default 侧那份
    //(名字在 TPA 里的一律装 TPA 那份), 业务目录里的同名件用不上。
    // 按文件名比对(解析器按文件名找件, TPA 的名字也取自文件名), 改过名的文件不在此列。
    // 一个文件扫挂了只缺它的命令, 后面的照扫, 警告点名是哪个文件
    private static void ReadApps(string dir, HashSet<string> core, Dictionary<string, CommandInfo> commands)
    {
        var names = core.Concat(Defaults.FrameworkDlls()).Select(Path.GetFileName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var apps = AssemblyFiles(dir, Recurse).Where(f => !names.Contains(Path.GetFileName(f))).ToList();
        // 业务命令的基类、注解都在 aix 自己的文件里, 解析池要带上 core
        using var loader = NewLoader(core.Concat(apps));
        foreach (var file in apps)
            try
            {
                ReadCommand(loader, file, commands);
            }
            catch (Exception e)
            {
                Logger.WriteError($"aix: command scan failed in '{file}': {e.Message}");
            }
    }

    // MLC 只认构造时给的解析池: 给定的文件 + 框架件, 名字不在池里就解析失败
    private static MetadataLoadContext NewLoader(IEnumerable<string> files)
    {
        return new MetadataLoadContext(new PathAssemblyResolver(
            files.Concat(Defaults.FrameworkDlls()).Where(HasNeutralCulture)));
    }

    // 列出目录下的 dll,统一成全路径:exe 旁目录可能是 8.3 短名写法(如经 ADMINI~1 启动),
    // 展开归一之后同一个文件才认得出来。经不同的联接/符号链接到达同一目录认不出,只会多出重复警告,命令照常可用
    private static HashSet<string> AssemblyFiles(string dir, EnumerationOptions options)
    {
        return Directory.GetFiles(dir, "*.dll", options)
            .Select(Path.GetFullPath)
            .Where(HasNeutralCulture)
            .ToHashSet(PathComparer);
    }

    // 命令发现只读类型, 不读取本地化文本; 卫星件既不扫描也不进入解析池
    private static bool HasNeutralCulture(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata) return false;
            var reader = pe.GetMetadataReader();
            return reader.GetString(reader.GetAssemblyDefinition().Culture).Length == 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or BadImageFormatException)
        {
            // 这里仅筛选语种, 读不出的留给原有逐文件扫描报出具体原因
            return true;
        }
    }

    // 建树失败、且业务侧有命令时,退回只用内建命令建树:业务命令跨 dll 挂父(Parent=typeof),
    // 父所在的文件扫挂了,子命令就找不到父,整棵树建不起来——业务侧的问题不该连累 help/version
    private static Dictionary<string, CommandInfo> BuildTreeOrBuiltin(
        Dictionary<string, CommandInfo> commands, Dictionary<string, CommandInfo> builtin, string dir)
    {
        try
        {
            return BuildTree(commands);
        }
        catch (Exception e) when (commands.Count > builtin.Count)
        {
            Logger.WriteError($"aix: commands in '{dir}' ignored: {e.Message}");
            // BuildTree 会把子命令挂进父节点的 Subs,重建前清掉上一次挂上去的
            foreach (var node in commands.Values) node.Subs.Clear();
            return BuildTree(builtin);
        }
    }

    // 一个文件的命令先收齐、查完重复再一起并入:中途出错的文件一条命令都不留,
    // 跟警告里"这个文件扫挂了"对得上
    private static void ReadCommand(MetadataLoadContext mlc, string file, Dictionary<string, CommandInfo> commands)
    {
        using var fs = File.OpenRead(file);
        using var pe = new PEReader(fs);
        // 没有 metadata 的可能是 native dll
        if (!pe.HasMetadata) return;

        var found = new List<CommandInfo>();
        foreach (var type in mlc.LoadFromStream(fs).GetTypes())
            if (Resolve(type, file) is { } cmd)
                found.Add(cmd);

        // 收集表按类型 FullName 键:BuildTree 拿 ParentType(也是 FullName)在这查父。
        // 不同程序集撞同一个类名 = 有一条命令会无声消失,当场报错点名两条 dll。
        // 同一程序集的另一份拷贝也报在这里(类型再解析一遍会撞名,内容不同时 MLC 装载就先失败)
        foreach (var cmd in found)
            if (commands.TryGetValue(cmd.Classname, out var dup))
                throw new Exception($"command class '{cmd.Classname}' found in both '{dup.Dll}' and '{cmd.Dll}'");

        foreach (var cmd in found) commands.Add(cmd.Classname, cmd);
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
