using Aix.Cmd;
using Aix.Hosting.Commands;

namespace SampleBoot;

// 用可预测的输出和退出码检查管理命令是否原样转发参数和结果。
[Command("probe", Parent = typeof(Admin))]
public sealed class AdminProbe(CommandContext ctx) : Command(ctx)
{
    // 按顺序输出参数，写入错误信息并返回非零退出码。
    // 说明：传入 hold 时等待测试放行，以模拟尚未完成的命令。
    [Action(Default = true, Raw = true)]
    public async Task<int> Run(string[] args)
    {
        if (args is ["hold"])
        {
            // 测试在发出 hold 请求前已通过 AppContext 设置两个信号，供不同加载上下文共享。
            var started = (TaskCompletionSource)AppContext.GetData("SampleBoot.Started")!;
            var release = (TaskCompletionSource)AppContext.GetData("SampleBoot.Release")!;
            // 有的测试会在动作结束后保留上下文，检查它是否连带保留旧版装载计划。
            if (AppContext.GetData("SampleBoot.Capture") is Action<CommandContext> capture)
                capture(CommandContext);
            started.SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }

        CommandContext.Output.Write(string.Join('|', args));
        CommandContext.Error.Write("details");
        return 7;
    }
}
