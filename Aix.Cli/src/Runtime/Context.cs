using Aix.Cli.Commands;
using Aix.Cli.Core;

namespace Aix.Cli.Runtime;

// 一次命令执行的随身环境,分发全流程的状态都在这:basedir 与命令清单是全命令一样的底座,
// words/options 是本次命令行的切词产物,随分发逐步被吃(命令词/子命令词/动作词逐个出头,
// Runner 绑完即弃)。
// 构造收 basedir 与原始 args 并切词;命令表由 Aix.Run(先 SelfLoad 内建命令,再扫描)经 AddCommands 登记,
// 之后 Runner 拿到的就是可分发的现成状态。
// 它们是框架侧(Runner)的分发状态,不给外部的命令子类开面(内建的 help 与它在同一个程序集)——
// 命令的输入走动作方法的类型化参数,不给字符串取值留后门
public sealed class Context
{
    private const string OptionPrefix = "--";

    // 全量命令表(根命令):只经 AddCommands 登记,对外只给只读的 Commands
    private readonly Dictionary<string, CommandInfo> _commands = new(StringComparer.OrdinalIgnoreCase);

    // 命令行裸词(-- 之外的全部,顺序保留)
    private List<string> Words { get; }
    public string Basedir { get; init; }

    // 全量命令表:help 这类要列清单的命令从这儿读
    // key: Command.Name, 一级命令不能重名
    public IReadOnlyDictionary<string, CommandInfo> Commands => _commands;

    // -- 选项:同键可重复 = 数组(--items=a --items=b 逐个进袋),Runner 按动作方法的参数名
    // 绑定,绑完即弃;未认领的键报 unknown option
    internal Dictionary<string, List<string>> Options { get; }

    internal Context(string basedir, string[] args)
    {
        Basedir = basedir;
        (Words, Options) = ParseArgs(args);
    }

    internal void AddCommands(params CommandInfo[] commands)
    {
        foreach (var command in commands)
        {
            // 同一条命令(Equals:名字+类名+所在程序集)再登记一次跳过,留先登记的那份;不同的才算重名。
            // 内建命令会先由 SelfLoad 登记,扫描时又从 aix.dll 收到一次。
            // 已知限制:留下的是 SelfLoad 那份(树里只有 aix.dll 自己的命令)。内建命令现在都关了扩展(Extensible = false),
            // 以后若有开放扩展的内建命令,扫描树上别的程序集挂过来的子命令会随扫描那份一起被丢,到时改成以扫描树为准
            if (_commands.TryGetValue(command.Name, out var old))
            {
                if (!old.Equals(command))
                    throw new Exception($"duplicated command {command.Name} found in {command.Dll} and {old.Dll}");
                continue;
            }

            _commands.Add(command.Name, command);
        }
    }

    // 吃头:取走并移除剩余裸词的第一个;没有词给 null——零词意味着什么由 Runner 决定
    internal string? PopWord()
    {
        if (PeekWord() is not { } word) return null;
        Words.RemoveAt(0);
        return word;
    }

    // 看头不吃:剩余裸词的第一个,没有给 null——下钻要先认头是不是子命令名再决定吃不吃
    internal string? PeekWord()
    {
        return Words.Count > 0 ? Words[0] : null;
    }

    // 按名字查命令表(比较器已忽略大小写,与下钻/动作名同一口径)
    internal CommandInfo? FindCommand(string name)
    {
        return _commands.GetValueOrDefault(name);
    }

    // 往选项袋里补值:help 在构造里把路径裸词转成 --commands(见 Commands/Help.cs)
    internal void AddOption(string key, string val)
    {
        if (!Options.TryGetValue(key, out var list))
        {
            list = [];
            Options[key] = list;
        }

        list.Add(val);
    }

    // 纯切词:-- 开头进选项表(--key=val,裸 --key 当 true),其余全是裸词,相对顺序保留。
    // 哪个词是命令、子命令、动作词是查表分发的事(Runner 先逐层吃头下钻,再挑动作),
    // 词法层不做语义判断;选项位置随意(aix server --name=game start 与 aix server start --name=game 同效)
    private static (List<string> Words, Dictionary<string, List<string>> Options) ParseArgs(string[] args)
    {
        var words = new List<string>();
        // 选项按参数名绑定,大小写不敏感:命令行敲 --Node 也能对上参数 node;
        // 同键可重复 = 数组的取值形态(--items=a --items=b),值按出现顺序追加
        var options = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        foreach (var arg in args)
            if (!arg.StartsWith(OptionPrefix))
            {
                words.Add(arg);
            }
            else
            {
                // --key=value -> key=value
                var body = arg[2..];
                var pos = body.IndexOf('=');
                var key = pos < 0 ? body : body[..pos];
                var val = pos < 0 ? "true" : body[(pos + 1)..];
                if (!options.TryGetValue(key, out var list))
                {
                    list = [];
                    options[key] = list;
                }

                list.Add(val);
            }

        return (words, options);
    }
}
