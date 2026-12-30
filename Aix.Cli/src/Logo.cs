using System.Runtime.InteropServices;
using System.Text;
using Aix.Cmd;

namespace Aix.Cli;

/// <summary>
/// 生成 aix 启动时显示的字符画。
/// 说明：支持彩色输出时随机选择一种从左到右的渐变，空白处保持终端默认色。
/// </summary>
internal static partial class Logo
{
    // 未添加颜色的启动字符画。
    private const string Plain =
        """
        ┌──────┐┌─────────┐  ┌──┐
        │ ┌──┐ │└─┐ ┌────┐└──┘┌─┘
        │ └──┘ │  │ │    │    │
        │ ┌──┐ │  │ │  ┌─┘┌──┐└─┐
        │ │  │ └──┘ └─┐│ ┌┘  └┐ │
        └─┘  └────────┘└─┘    └─┘
        """;

    // 启动字符画可用的渐变配色。
    // 说明：每组按从左到右的顺序记录终端 256 色表中的编号，行末标明起止颜色。
    private static readonly int[][] Gradients =
    [
        [30, 37, 44, 51, 87, 123], // 青色 #008787 → #87FFFF
        [33, 39, 45, 51], // 青蓝 #0087FF → #00FFFF
        [243, 245, 247, 249, 251, 253, 255], // 银灰 #767676 → #EEEEEE
        [28, 34, 40, 46, 83, 120], // 绿色 #008700 → #87FF87
        [196, 202, 208, 214, 220, 226], // 金红 #FF0000 → #FFFF00
        [129, 165, 201, 207, 213] // 粉紫 #AF00FF → #FF87FF
    ];

    // 将终端显示样式恢复为默认值的控制序列。
    private const string Reset = "\e[0m";

    /// <summary>
    /// 生成适合当前终端的启动字符画，标准输出重定向时返回 null。
    /// 说明：设置 NO_COLOR 时返回纯文本。非 Windows 系统还要求 TERM 已设置且不为 dumb 才启用颜色。
    /// </summary>
    public static string? Render()
    {
        // 重定向的输出可能由脚本读取，不能混入装饰性文字。
        if (Console.IsOutputRedirected) return null;

        PrepareConsole();
        return CanColor() ? Colorize(Plain, PickColors()) : Plain;
    }

    // 随机选择一组渐变色，并按字符画的最大行宽分配各色的起始列。
    private static (int Column, string Color)[] PickColors()
    {
        var gradient = Gradients[Random.Shared.Next(Gradients.Length)];
        var width = Plain.Split('\n').Max(line => line.TrimEnd('\r').Length);
        return Spread(gradient, width);
    }

    // 将指定列宽均分给各个颜色，返回每种颜色的起始列和控制序列。
    // 说明：列号从零开始，分界位置向下取整。
    internal static (int Column, string Color)[] Spread(int[] gradient, int width)
    {
        var colors = new (int Column, string Color)[gradient.Length];
        for (var k = 0; k < gradient.Length; k++)
            colors[k] = (k * width / gradient.Length, Color256(gradient[k]));
        return colors;
    }

    /// <summary>
    /// 按列为字符画中的非空白字符着色。
    /// 说明：连续同色字符共用一个颜色序列，遇到空白或文本结束时恢复默认样式。
    /// </summary>
    /// <param name="art">字符画，支持 \n 和 \r\n 换行。</param>
    /// <param name="colors">按起始列升序排列的颜色控制序列，列号从零开始。</param>
    internal static string Colorize(string art, (int Column, string Color)[] colors)
    {
        var sb = new StringBuilder();
        string? current = null; // 用 null 表示终端默认色，避免为相邻空白重复写入复位序列。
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

    // 查找指定列的颜色控制序列，第一种颜色的起始列之前返回 null。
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

    // 生成指定 256 色表索引对应的前景色控制序列。
    // 说明：渐变使用 16 至 255 号颜色，避开随终端主题变化的前 16 色，也不要求终端支持真彩色。
    internal static string Color256(int index)
    {
        return $"\e[38;5;{index}m";
    }

    // 根据输出目标、系统和环境变量判断是否启用彩色输出。
    private static bool CanColor()
    {
        return !Console.IsOutputRedirected
               && Environment.GetEnvironmentVariable("NO_COLOR") is null
               && (OperatingSystem.IsWindows()
                   || (Environment.GetEnvironmentVariable("TERM") is { } term && term != "dumb"));
    }

    // 为 Windows 控制台设置输出编码并尝试启用颜色控制序列。
    // 说明：使用 Unicode 编码可避免当前代码页无法表示字符画中的线条。重定向时不改控制台设置。
    // 注意：更改输出编码会切换当前控制台的代码页，进程退出后也可能保留该设置。
    private static void PrepareConsole()
    {
        if (Console.IsOutputRedirected || !OperatingSystem.IsWindows()) return;

        Console.OutputEncoding = Encoding.UTF8;
        var handle = GetStdHandle(-11); // STD_OUTPUT_HANDLE
        if (GetConsoleMode(handle, out var mode))
            SetConsoleMode(handle, mode | 0x0004); // ENABLE_VIRTUAL_TERMINAL_PROCESSING
    }

    // 获取指定标准流的 Windows 句柄。
    [LibraryImport("kernel32.dll")]
    private static partial nint GetStdHandle(int nStdHandle);

    // 读取 Windows 控制台的当前模式，以便启用颜色控制序列时保留其他设置。
    // 注意：系统函数返回四字节布尔值，读取和设置模式时都要显式指定封送方式。
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetConsoleMode(nint handle, out uint mode);

    // 更新 Windows 控制台模式，让控制台按颜色控制序列显示字符画。
    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetConsoleMode(nint handle, uint mode);
}
