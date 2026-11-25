using System.Runtime.InteropServices;
using System.Text;
using Aix.Cli.Runtime;

namespace Aix.Cli;

/// <summary>
/// aix 工具的启动 logo:打到控制台的字符画。支持彩色的终端上只有 ▄ 和 █ 两种笔画着色,
/// 其余字符保持终端默认色。
/// </summary>
public static partial class Logo
{
    private const string Plain =
        """
        ╔═══════╗ ╔═════╗ ╔═══╗ ╔═══╗
        ║ ╔═══╗ ║ ╚═╗ ╔═╝ ╚═╗ ╚═╝ ╔═╝
        ║ ╚═══╝ ║   ║ ║     ║     ║
        ║ ╔═══╗ ║   ║ ║   ╔═╝ ╔═╗ ╚═╗
        ║ ║   ║ ║ ╔═╝ ╚═╗ ║ ╔═╝ ╚═╗ ║
        ╚═╝   ╚═╝ ╚═════╝ ╚═╝     ╚═╝
        """;

    /**

┏━┃┛┃ ┃
┏━┃┃ ┛
┛ ┛┛┛ ┛

       d8888 8888888 Y88b   d88P
      d88888   888    Y88b d88P
     d88P888   888     Y88o88P
    d88P 888   888      Y888P
   d88P  888   888      d888b
  d88P   888   888     d88888b
 d8888888888   888    d88P Y88b
d88P     888 8888888 d88P   Y88b


╔═══════╗ ╔═════╗ ╔═══╗ ╔═══╗
║ ╔═══╗ ║ ╚═╗ ╔═╝ ╚═╗ ╚═╝ ╔═╝
║ ╚═══╝ ║   ║ ║     ║     ║
║ ╔═══╗ ║   ║ ║   ╔═╝ ╔═╗ ╚═╗
║ ║   ║ ║ ╔═╝ ╚═╗ ║ ╔═╝ ╚═╗ ║
╚═╝   ╚═╝ ╚═════╝ ╚═╝     ╚═╝



     */
    private const string Reset = "\e[0m";

    /// <summary>
    /// 把 logo 打到控制台。stdout 被重定向时不输出(管道/文件/命令替换拿走的是数据,
    /// 九行字符画混进去就脏了);环境能显示彩色时,只有 ▄ 和 █ 着色,其余字符保持终端默认色;
    /// 不能显示彩色时(设置了 NO_COLOR 环境变量)原样输出。
    /// </summary>
    /// <param name="r">红色分量,0-255。</param>
    /// <param name="g">绿色分量,0-255。</param>
    /// <param name="b">蓝色分量,0-255。</param>
    public static void Print(int r = 0x17, int g = 0x5E, int b = 0x43)
    {
        // 重定向时不打:logo 是给人看的装饰,重定向出去的 stdout 是给脚本读的数据
        if (Console.IsOutputRedirected) return;

        PrepareConsole();
        Logger.WriteLine();
        Logger.WriteLine(CanColor() ? Colorize(Plain, r, g, b) : Plain);
        Logger.WriteLine();
    }

    /// <summary>
    /// 给文本里的 ▄ 和 █ 字符加颜色序列:连续的目标字符共用一个开序列,结束处补一个复位序列。
    /// </summary>
    internal static string Colorize(string art, int r, int g, int b)
    {
        var color = $"\e[38;2;{r};{g};{b}m";
        var sb = new StringBuilder(art.Length + 128);
        var on = false;
        foreach (var ch in art)
        {
            if (ch is '▄' or '█')
            {
                if (!on)
                {
                    sb.Append(color);
                    on = true;
                }
            }
            else if (on)
            {
                sb.Append(Reset);
                on = false;
            }

            sb.Append(ch);
        }

        if (on) sb.Append(Reset);

        return sb.ToString();
    }

    private static bool CanColor()
    {
        return !Console.IsOutputRedirected
               && Environment.GetEnvironmentVariable("NO_COLOR") is null
               && (OperatingSystem.IsWindows()
                   || (Environment.GetEnvironmentVariable("TERM") is { } term && term != "dumb"));
    }

    // Windows 控制台在打印前要办两件事,都只在真实控制台下才有效(输出重定向时一律跳过:
    // 设输出编码会抛异常,VT 开关对管道无意义)。
    // 1) 输出编码切到 UTF-8:中文系统默认 GBK,里面没有 ▄▒░ 这些字形,直接写会变成一串 ?;
    // 2) 打开 ANSI 解释开关:旧控制台默认不认颜色序列,Windows Terminal 与 Linux/macOS 不需要。
    // 副作用:第 1 步等同对当前窗口执行 chcp 65001,进程退出后该窗口保持 UTF-8 代码页。
    private static void PrepareConsole()
    {
        if (Console.IsOutputRedirected || !OperatingSystem.IsWindows()) return;

        Console.OutputEncoding = Encoding.UTF8;
        var handle = GetStdHandle(-11); // STD_OUTPUT_HANDLE
        if (GetConsoleMode(handle, out var mode))
            SetConsoleMode(handle, mode | 0x0004); // ENABLE_VIRTUAL_TERMINAL_PROCESSING
    }

    // LibraryImport 在编译期生成封送代码(SYSLIB1054)。
    // Win32 的 BOOL 返回值是 4 字节,LibraryImport 对 bool 不做默认假设,必须显式标注封送方式。
    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int nStdHandle);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleMode(nint handle, out uint mode);

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleMode(nint handle, uint mode);
}
