using System.Collections.Immutable;

namespace Aix.Cmd;

// 一次调用的输入。命令可以在构造时取走自己的路径词，或将它们转成选项；
// 剩余的词用于挑选动作，选项则按动作方法的参数名绑定。
public class Context
{
    private const string OptionPrefix = "--";
    private readonly Queue<string> _words = new();
    private readonly Dictionary<string, OptionValues> _options = new(StringComparer.OrdinalIgnoreCase);

    // 程序名之后的完整参数序列；独立于调用方的数组和下面用于分发的切词状态。
    public IReadOnlyList<string> Args { get; }

    // 已建好的根命令按名称查找；调用方之后修改传入的集合，不会改变本次调用看到的命令。
    public IReadOnlyDictionary<string, CommandInfo> Commands { get; }

    public Context(string[] args) : this(args, []) { }

    public Context(string[] args, IEnumerable<CommandInfo> commands, int? parseCount = null)
    {
        ArgumentNullException.ThrowIfNull(args);
        var count = parseCount ?? args.Length;
        ArgumentOutOfRangeException.ThrowIfNegative(count, nameof(parseCount));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(count, args.Length, nameof(parseCount));

        Commands = commands.ToImmutableDictionary(cmd => cmd.Name, StringComparer.OrdinalIgnoreCase);
        var snapshot = ImmutableArray.CreateRange(args);
        Args = snapshot;
        foreach (var arg in snapshot.AsSpan(0, count))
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

    // 保留首次出现的顺序和拼写；不直接暴露字典的 Keys（其同步根会暴露字典）。
    public IEnumerable<string> OptionNames
    {
        get
        {
            foreach (var name in _options.Keys)
                yield return name;
        }
    }

    // 未提供返回 null；已有选项的只读视图也能看到之后追加的值。
    public IReadOnlyList<string>? GetOption(string name) => _options.GetValueOrDefault(name);

    public void AddOption(string key, string val)
    {
        if (!_options.TryGetValue(key, out var values))
        {
            values = new OptionValues();
            _options.Add(key, values);
        }

        values.Add(val);
    }

    // 不把 List 或它的同步根交给外部；重复读取同一选项不必复制或重新包装。
    private sealed class OptionValues : IReadOnlyList<string>
    {
        private readonly List<string> _values = [];
        internal void Add(string value) => _values.Add(value);
        public int Count => _values.Count;
        public string this[int index] => _values[index];
        public IEnumerator<string> GetEnumerator() => _values.GetEnumerator();
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
