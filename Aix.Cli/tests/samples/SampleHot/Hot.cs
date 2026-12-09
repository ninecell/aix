using Aix.Cmd;

namespace SampleHot;

// 热侧样例命令: 本 dll 拷进部署目录、从该目录启动时被 aix 扫到,
// 第一次执行时经 Assemblies.Require 装进它自己的可卸载 ALC（AssemblyLoadContext）, 不进 Default
[Command("hot-demo", Desc = "热侧样例")]
public sealed class Hot(Context ctx) : Command(ctx)
{
    [Action(true, Desc = "默认动作")]
    public int Run()
    {
        WriteLine("hot run");
        return 0;
    }

    [Action(false, Desc = "显示命令元数据")]
    public int Inspect(string[] names)
    {
        foreach (var name in names)
        {
            if (!Context.Commands.TryGetValue(name, out var command))
                throw new UsageException($"unknown command '{name}'");
            Describe(command);
        }
        return Ok;
    }

    private static void Describe(CommandInfo command)
    {
        WriteLine($"{command.Path}: {command.Name} ({command.AsmName}/{command.Classname})");
        foreach (var action in command.Actions)
        {
            var args = string.Join(", ", action.Args.Select(arg => $"{arg.Name}: {arg.Type}"));
            WriteLine($"  {action.Name}({args})");
        }
        foreach (var sub in command.Subs)
            Describe(sub);
    }
}
