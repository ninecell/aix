using Aix.Cli.Core;

namespace Aix.Cli.Runtime;

// 一次命令执行的随身环境,分发全流程的状态都在这:basedir 与命令清单是全命令一样的底座,
// Words/Options 是本次命令行的切词产物,随分发逐步被吃(命令词/子命令词/动作词逐个出头,
// Runner 绑完即弃)。
// Words/Options 是 internal:框架侧(dispatch/Runner)的分发状态,命令子类不经手——
// 命令的输入走动作方法的类型化参数,不给字符串取值留后门
public sealed class Context(
    string basedir,
    // 所有命令列表
    Dictionary<string, CommandInfo> commands,
    // 命令行裸词(-- 之外的全部,顺序保留)
    List<string> words,
    // 命令行选项(--key=val,大小写不敏感)
    Dictionary<string, string> options)
{
    public string Basedir { get; init; } = basedir;

    // 全量命令表:help 这类要列清单的命令从这儿读
    public Dictionary<string, CommandInfo> Commands { get; } = commands;

    // 剩余裸词:dispatch 逐词吃头(命令词/子命令词,经 PopWord/PeekWord),Runner 取首词挑动作,
    // 之后的全部进动作的末参 string[]
    internal List<string> Words { get; } = words;

    // -- 选项:Runner 按动作方法的参数名绑定,绑完即弃;未认领的键报 unknown option
    internal Dictionary<string, string> Options { get; } = options;

    // 吃头:取走并移除剩余裸词的第一个;没有词给 null——零词意味着什么是 dispatch 的决策
    internal string? PopWord()
    {
        if (PeekWord() is not { } word) return null;
        Words.RemoveAt(0);
        return word;
    }

    // 看头不吃:剩余裸词的第一个,没有给 null——下钻要先认头是不是子命令名再决定吃不吃
    internal string? PeekWord() => Words.Count > 0 ? Words[0] : null;

    // 按名字查命令表(表在扫描侧建,比较器已忽略大小写,与下钻/动作名同一口径)
    internal CommandInfo? FindCommand(string name) => Commands.TryGetValue(name, out var cmd) ? cmd : null;
}
