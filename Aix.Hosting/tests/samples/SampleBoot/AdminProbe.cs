using Aix.Cmd;
using Aix.Hosting.Commands;

namespace SampleBoot;

// 命令装在独立临时上下文里，跨上下文只传递框架类型的同步信号。
[Command("probe", Parent = typeof(Admin))]
public sealed class AdminProbe(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true, Raw = true)]
    public async Task<int> Run(string[] args)
    {
        if (args is ["hold"])
        {
            var started = (TaskCompletionSource)AppContext.GetData("SampleBoot.Started")!;
            var release = (TaskCompletionSource)AppContext.GetData("SampleBoot.Release")!;
            started.SetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10));
        }

        CommandContext.Output.Write(string.Join('|', args));
        CommandContext.Error.Write("details");
        return 7;
    }
}
