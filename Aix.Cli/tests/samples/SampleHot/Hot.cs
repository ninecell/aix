using Aix.Cmd;

namespace SampleHot;

// 热侧样例命令: 本 dll 拷进部署目录、从该目录启动时被 aix 扫到,
// 同一个命令既有普通动作也有启动动作，两者都不进 Default。
[Command("hot-demo", Desc = "热侧样例")]
public sealed class Hot(CommandContext ctx) : Command(ctx)
{
    [Action("默认动作", Default = true)]
    public async Task<int> Run()
    {
        await Task.Yield();
        WriteLine("hot run");
        return 0;
    }

    [Action("模拟启动节点", Host = true)]
    public async Task<int> Launch(bool fail = false)
    {
        await Task.Yield();
        if (fail) throw new Exception("launch failed");
        return Ok;
    }

    [Action("显示命令元数据")]
    public int Inspect(string[] names)
    {
        foreach (var name in names)
        {
            if (!CommandContext.Commands.TryGetValue(name, out var command))
                throw new UsageException($"unknown command '{name}'");
            Describe(command);
        }
        return Ok;
    }

    private void Describe(CommandInfo command)
    {
        WriteLine($"{command.Path}: {command.Name} ({command.AsmName}/{command.Classname})");
        foreach (var action in command.Actions)
        {
            var args = string.Join(", ", action.Args.Select(arg => $"{arg.Name}: {arg.Type}"));
            WriteLine($"  {action.Name}({args})");
        }
        foreach (var sub in command.Children)
            Describe(sub);
    }
}
