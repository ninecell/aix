namespace Aix.Cmd;

// 所有 command 的基类:把执行器造实例时递进来的 Context 收下来给动作方法用,
// 再给子类两条输出能力——动作方法里裸调 WriteLine/WriteError 即可,不用摸静态类
public abstract class Command(Context ctx)
{
    // 正常
    public const int Ok = 0;

    // 命令错误
    public const int Error = 1;

    // 用法错误
    public const int Invalid = 2;

    protected readonly Context Context = ctx;

    // 命令的输出能力:执行结果走 WriteLine(stdout),出错走 WriteError(stderr);
    // 在节点内执行时，输出随本次调用返回，不写到服务器控制台。
    public static void WriteLine(string? txt = null)
    {
        CommandOutput.WriteLine(txt);
    }

    public static void WriteError(string? txt = null)
    {
        CommandOutput.WriteError(txt);
    }
}
