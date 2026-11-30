using Aix.Alc;
using Aix.Cli.Core;

namespace Aix.Cli.Runtime;

// 找出给定程序集中所有标注了 [Command] 注解的命令

public static partial class Discover
{
    // 从给定 dir 中扫描所有 dll 并获取 [Command] 列表
    public static void Scan(Context ctx)
    {
        var commands = new Dictionary<string, CommandInfo>();
        foreach (var meta in Metadata.Metas().Values)
            try
            {
                foreach (var type in meta.Assembly.GetTypes())
                    if (Resolve(type, meta.Dll) is { } cmd)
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
                Logger.WriteError($"aix: command scan failed in '{meta}': {e.Message}");
            }

        var tree = BuildTree(commands);
        ctx.AddCommands([.. tree.Values]);
    }
}
