using Aix.Cmd;

namespace SampleHot;

[Command("option-probe")]
public sealed class OptionProbe(CommandContext ctx) : Command(ctx)
{
    public enum Mode { Fast, Slow }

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
