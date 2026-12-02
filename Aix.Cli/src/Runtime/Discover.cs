using System.Reflection;
using Aix.Alc;
using Aix.Cli.Core;

namespace Aix.Cli.Runtime;

// 找出给定程序集中所有标注了 [Command] 注解的命令

public static partial class Discover
{
    // 从给定的程序集(按 metadata 里的路径读)找出 [Command], 建成命令树, 返回根命令表。
    // metas 里每个程序集只能有一个文件(Metadata.Scan 的返回值满足)
    public static Dictionary<string, CommandInfo> Scan(IReadOnlyList<Metadata> metas)
    {
        var files = metas.Select(m => m.Dll).ToArray();
        var pool = files.Concat(Defaults.FrameworkAssemblies());
        using var loader = new MetadataLoadContext(new PathAssemblyResolver(pool));

        var commands = new Dictionary<string, CommandInfo>();
        foreach (var file in files)
            try
            {
                using var stream = File.OpenRead(file);
                var asm = loader.LoadFromStream(stream);
                foreach (var type in asm.GetTypes())
                    if (Resolve(type, file) is { } cmd)
                    {
                        // ParentType 记录的是父类型全名, 收集表必须按同一口径查找。
                        // 命令名可以在不同父节点下重复, 留给 BuildTree 按层级检查;
                        // 传进来的程序集每个只有一个文件(Metadata.Scan 保证), 同一个类全名再出现只能来自另一个程序集, 算重名
                        if (!commands.TryAdd(cmd.Classname, cmd))
                            throw new Exception(
                                $"duplicated command {cmd.Name} ({cmd.Classname}) in {cmd.Dll} and {commands[cmd.Classname].Dll}");
                    }
            }
            catch (Exception e)
            {
                Logger.WriteError($"aix: command scan failed in '{file}': {e.Message}");
            }

        return BuildTree(commands);
    }
}
