namespace Aix.Cmd;

// 所有 command 的基类:把执行器造实例时递进来的 Context 收下来给动作方法用,
// 再给子类两条输出能力——动作方法里裸调 WriteLine/WriteError 即可,不用摸静态类
public abstract class Command(CommandContext ctx)
{
    // 正常
    public const int Ok = 0;

    // 命令错误
    public const int Error = 1;

    // 用法错误
    public const int Invalid = 2;

    protected readonly CommandContext CommandContext = ctx;

    protected void WriteLine(string? text = null) => CommandContext.WriteLine(text);
    protected void WriteError(string? text) => CommandContext.WriteError(text);
}
