using System.Reflection;
using Aix.Alc;
using Aix.Cli.Core;

namespace Aix.Cli.Runtime;

// 找出给定程序集中所有标注了 [Command] 注解的命令

public static partial class Discover
{
    // 从给定的程序集(按 metadata 里的路径读)找出 [Command], 建成命令树, 返回根命令表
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
                        // 命令名可以在不同父节点下重复, 留给 BuildTree 按层级检查
                        if (commands.TryGetValue(cmd.Classname, out var old))
                        {
                            if (!old.Equals(cmd))
                                throw new Exception($"duplicated command {cmd.Name} in {cmd.Dll} and {old.Dll}");
                            continue;
                        }

                        commands.Add(cmd.Classname, cmd);
                    }
            }
            catch (Exception e)
            {
                Logger.WriteError($"aix: command scan failed in '{file}': {e.Message}");
            }

        return BuildTree(commands);
    }
}
