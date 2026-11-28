using System.Reflection;
using System.Reflection.PortableExecutable;
using Aix.Alc;
using Aix.Cli.Core;
using Aix.Utils;

namespace Aix.Cli.Runtime;

// 找出给定程序集中所有标注了 [Command] 注解的命令

public static partial class Discover
{
    // 从给定 dir 中扫描所有 dll 并获取 [Command] 列表
    public static Dictionary<string, CommandInfo> Scan(string dir)
    {
        var commands = new Dictionary<string, CommandInfo>();

        // basedir(apps): 住着业务命令, 扫挂了只降为警告, 内建命令照常能用。
        // 整段降级(目录读不了/解析池建不起来), 段内再逐个文件降级
        try
        {
            ReadApps(dir, commands);
        }
        catch (Exception e)
        {
            Logger.WriteError($"aix: command scan failed in '{dir}': {e.Message}");
        }

        return BuildTree(commands);
    }


    // 业务命令: 和 aix 自己的文件、TPA 里的文件同名的一律不读。dir 恰是(或包含)exe 旁目录时就是同一批文件,
    // 不跳过的话同一个 aix.dll 要扫两遍, 每条命令都报一次"命令类重复"; 业务目录里另一份同名件
    //(命令工程带出来的另一份构建的 aix.dll、某个包带进来的 mscorlib.dll)进了解析池, 解析器按名字把两份
    // 都装, 内容不同就报错, 整段业务命令跟着失败——运行时这些名字本来就只认 Default 侧那份
    //(名字在 TPA 里的一律装 TPA 那份), 业务目录里的同名件用不上。
    // 按文件名比对(解析器按文件名找件, TPA 的名字也取自文件名), 改过名的文件不在此列。
    // 一个文件扫挂了只缺它的命令, 后面的照扫, 警告点名是哪个文件
    private static void ReadApps(string dir, Dictionary<string, CommandInfo> commands)
    {
        var aix = new HashSet<string>
        {
            typeof(Aix).Assembly.Location
        };
        // 纯 .NET 框架 + aix.Cli 项目的程序集
        var core = aix.Concat(Defaults.FrameworkDlls());
        // 纯 业务层的程序集(即: 排除 .Net 框架 + aix.Cli 项目之外)
        var apps = Dirs.AssemblyFiles(dir, true).Where(f => !core.Contains(f)).ToList();
        // 给 MetadataLoadContext 解析程序集所使用的，全量程序集的列表
        var pool = core.Concat(apps).Distinct().ToList();

        using var loader = new MetadataLoadContext(new PathAssemblyResolver(pool /*.Where(HasNeutralCulture)*/));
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
}
