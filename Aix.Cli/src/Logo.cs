using System.Runtime.InteropServices;
using System.Text;
using Aix.Cmd;

namespace Aix.Cli;

/// <summary>
/// aix 工具的启动 logo:打到控制台的字符画。支持彩色的终端上笔画(空白以外的字符)从左到右渐变着色,
/// 每次随机挑一套渐变;笔画之间的空隙保持终端默认色。
/// </summary>
public static partial class Logo
{
    private const string Plain =
        """
        ┌──────┐┌─────────┐  ┌──┐
        │ ┌──┐ │└─┐ ┌────┐└──┘┌─┘
        │ └──┘ │  │ │    │    │
        │ ┌──┐ │  │ │  ┌─┘┌──┐└─┐
        │ │  │ └──┘ └─┐│ ┌┘  └┐ │
        └─┘  └────────┘└─┘    └─┘
        """;

    // 可选的几套渐变:每套是一串 256 色编号,从左到右、由暗到亮排;打印时随机挑一套,
    // 把字符画的各列平均分给这一套的几种颜色。注释里是首尾两种颜色的值。
    private static readonly int[][] Gradients =
    [
        [30, 37, 44, 51, 87, 123], // 青色 #008787 → #87FFFF
        [33, 39, 45, 51], // 青蓝 #0087FF → #00FFFF
        [243, 245, 247, 249, 251, 253, 255], // 银灰 #767676 → #EEEEEE
        [28, 34, 40, 46, 83, 120], // 绿色 #008700 → #87FF87
        [196, 202, 208, 214, 220, 226], // 金红 #FF0000 → #FFFF00
        [129, 165, 201, 207, 213] // 粉紫 #AF00FF → #FF87FF
    ];

    private const string Reset = "\e[0m";

    /// <summary>
    /// 把 logo 打到控制台。stdout 被重定向时不输出(管道/文件/命令替换拿走的是数据,
    /// 字符画混进去就脏了);环境能显示彩色时,笔画按随机挑的一套渐变从左到右着色,笔画之间的空隙保持终端默认色;
    /// 不能显示彩色时(设置了 NO_COLOR 环境变量)原样输出。
    /// </summary>
    public static void Print()
    {
        // 重定向时不打:logo 是给人看的装饰,重定向出去的 stdout 是给脚本读的数据
        if (Console.IsOutputRedirected) return;

        PrepareConsole();
        Command.WriteLine();
        Command.WriteLine(CanColor() ? Colorize(Plain, PickColors()) : Plain);
        Command.WriteLine();
    }

    // 随机挑一套渐变,按字符画最宽那一行的列数铺开
    private static (int Column, string Color)[] PickColors()
    {
        var gradient = Gradients[Random.Shared.Next(Gradients.Length)];
        var width = Plain.Split('\n').Max(line => line.TrimEnd('\r').Length);
        return Spread(gradient, width);
    }

    // 把 width 列平均分给 gradient 里的几种颜色:第 k 种颜色(k 和列都从 0 数)从第 k × width ÷ 颜色数 列开始(整数除法)
    internal static (int Column, string Color)[] Spread(int[] gradient, int width)
    {
        var colors = new (int Column, string Color)[gradient.Length];
        for (var k = 0; k < gradient.Length; k++)
            colors[k] = (k * width / gradient.Length, Color256(gradient[k]));
        return colors;
    }

    /// <summary>
    /// 给文本里的笔画(空白以外的字符)加颜色序列,颜色看笔画所在的列:
    /// 同色的连续笔画共用一个开序列,换颜色时直接写新颜色的开序列,碰到空白或文本结束时补一个复位序列。
    /// </summary>
    /// <param name="art">字符画,换行可以是 \n 或 \r\n。</param>
    /// <param name="colors">每种颜色从哪一列开始用(从 0 数)和它的开序列,按起始列从小到大排。</param>
    internal static string Colorize(string art, (int Column, string Color)[] colors)
    {
        var sb = new StringBuilder();
        string? current = null; // 正在生效的颜色序列,null 表示终端默认色
        var column = 0;
        foreach (var ch in art)
        {
            var color = char.IsWhiteSpace(ch) ? null : ColorAt(colors, column);
            if (color != current)
            {
                sb.Append(color ?? Reset);
                current = color;
            }

            sb.Append(ch);
            column = ch == '\n' ? 0 : column + 1;
        }

        if (current != null) sb.Append(Reset);

        return sb.ToString();
    }

    // 这一列的笔画用哪种颜色:起始列不超过它的最后一种;
    // 第一种颜色的起始列之前的笔画不着色,保持终端默认色
    private static string? ColorAt((int Column, string Color)[] colors, int column)
    {
        string? color = null;
        foreach (var (start, sequence) in colors)
        {
            if (start > column) break;
            color = sequence;
        }

        return color;
    }

    // 256 色表第 index 号颜色的前景色开序列。16-255 号是固定颜色(值是 xterm 定的,主流终端默认都沿用),
    // 0-15 号跟着终端的配色方案变,不用;也不用 24 位真彩序列,老一些的终端和 tmux/screen 支持得不全
    internal static string Color256(int index)
    {
        return $"\e[38;5;{index}m";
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
