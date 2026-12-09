using System.Collections.Immutable;

namespace Aix.Cmd;

// 一次调用的输入。命令可以在构造时取走自己的路径词，或将它们转成选项；
// 剩余的词用于挑选动作，选项则按动作方法的参数名绑定。
public class Context
{
    private const string OptionPrefix = "--";
    private readonly Queue<string> _words = new();

    // 同一个选项可重复，值按出现顺序绑定；不向命令公开可变字典。
    internal Dictionary<string, List<string>> Options { get; } = new(StringComparer.OrdinalIgnoreCase);

    // 程序名之后的完整参数序列；独立于调用方的数组和下面用于分发的切词状态。
    public IReadOnlyList<string> Args { get; }

    public Context(string[] args) : this(args, args.Length) { }

    internal Context(string[] args, int parseCount)
    {
        var snapshot = ImmutableArray.CreateRange(args);
        Args = snapshot;
        foreach (var arg in snapshot.AsSpan(0, parseCount))
        {
            if (!arg.StartsWith(OptionPrefix, StringComparison.Ordinal))
            {
                _words.Enqueue(arg);
                continue;
            }

            var body = arg[OptionPrefix.Length..];
            var pos = body.IndexOf('=');
            AddOption(pos < 0 ? body : body[..pos], pos < 0 ? "true" : body[(pos + 1)..]);
        }
    }

    public string? PopWord() => _words.TryDequeue(out var word) ? word : null;

    public string? PeekWord() => _words.TryPeek(out var word) ? word : null;

    public void AddOption(string key, string val)
    {
        if (!Options.TryGetValue(key, out var values))
        {
            values = [];
            Options.Add(key, values);
        }

        values.Add(val);
    }
}
