using Aix.Cmd;

namespace SampleHot;

// 提供带选项对象的外部命令，验证构造时机、参数顺序和默认值。
[Command("option-probe")]
public sealed class OptionProbe(CommandContext ctx) : Command(ctx)
{
    public enum Mode { Fast, Slow }

    // 汇总 Show 动作收到的选项，验证 modes 的输入顺序和 fallback 的默认值。
    // 说明：构造时输出一行标记，以便发现显示帮助或输入无效时误调用构造函数的情况。
    [Options]
    public sealed class Settings
    {
        public Settings([Desc("source name")] string source, Mode[] modes, Mode fallback = Mode.Slow)
        {
            Console.WriteLine("settings constructed");
            Summary = $"{source}:{string.Join(",", modes)}:{fallback}";
        }

        public string Summary { get; }
    }

    // 提供带默认边界值的结构体选项，验证省略参数时使用构造函数默认值。
    [Options]
    public readonly record struct Range(int start = 3, int end = 8);

    [Action]
    public int Show(Settings settings)
    {
        WriteLine(settings.Summary);
        return Ok;
    }

    [Action]
    public int Span(Range range)
    {
        WriteLine($"{range.start}..{range.end}");
        return Ok;
    }
}
