namespace Aix.Cmd;

// 为命令提供调用上下文、输出方法和退出码。
public abstract class Command(CommandContext ctx)
{
    // 命令执行成功时的退出码。
    public const int Ok = 0;

    // 命令执行失败时的退出码。
    public const int Error = 1;

    // 命令用法错误时的退出码。
    public const int Invalid = 2;

    // 本次命令调用的上下文。
    protected readonly CommandContext CommandContext = ctx;

    // 向本次调用的标准输出写一行。
    protected void WriteLine(string? text = null) => CommandContext.WriteLine(text);
    // 向本次调用的错误输出写一行。
    protected void WriteError(string? text) => CommandContext.WriteError(text);
}
