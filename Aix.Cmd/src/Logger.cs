namespace Aix.Cmd;

// CLI 终端输出的唯一通道(内部机具):stdout 给命令输出,stderr 给错误(用法页跟着错误走时也进 stderr)。
// 进来的口只有 Command.WriteLine/WriteError 两个公开静态方法:命令子类在动作方法里裸调那两个;
// 程序入口一侧的代码(报错收口、banner)不继承 Command,同样经它们进来。
// 静态方法、无状态:每次调用现取 Console 的流,
// 测试用 Console.SetOut/SetError 换流即可截住全部输出。
// 不进公开面:Aix.Logging 有个同名 Logger,两边都公开会在命令 dll 里打架(CS0104)
internal static class Logger
{
    internal static void WriteLine(string? txt = null)
    {
        Console.Out.WriteLine(txt);
    }

    internal static void WriteError(string? txt = null)
    {
        Console.Error.WriteLine(txt);
    }
}
