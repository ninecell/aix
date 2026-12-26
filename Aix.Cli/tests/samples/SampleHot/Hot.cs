using Aix.Cmd;

namespace SampleHot;

// 提供从部署目录按需加载的外部命令，验证动作名称不会改变程序集的加载位置。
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

    // 模拟异步启动成功或失败，验证两种情况下临时加载上下文都会释放。
    [Action("模拟启动节点")]
    public async Task<int> Launch(bool fail = false)
    {
        await Task.Yield();
        if (fail) throw new Exception("launch failed");
        return Ok;
    }

    // 输出指定根命令及其子命令的描述，验证外部命令能读取本次调用的命令表。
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

    // 按命令层级输出路径、声明类型、动作及选项信息。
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
