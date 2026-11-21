using Aix.Cli.Core;

namespace Aix.Cli.Runtime;

// 一次命令执行的随身环境,分发全流程的状态都在这:basedir 与命令清单是全命令一样的底座,
// words/options 是本次命令行的切词产物,随分发逐步被吃(命令词/子命令词/动作词逐个出头,
// Runner 绑完即弃)。
// 它们是框架侧(dispatch/Runner)的分发状态,不给命令子类开面——
// 命令的输入走动作方法的类型化参数,不给字符串取值留后门
public sealed class Context(
    string basedir,
    // 所有命令列表(已按命令层级构建好 tree 型结构)
    Dictionary<string, CommandInfo> commands,
    // 命令行裸词(-- 之外的全部,顺序保留)
    List<string> words,
    // 命令行选项(--key=val,同键可重复,大小写不敏感)
    Dictionary<string, List<string>> options)
{
    public string Basedir { get; init; } = basedir;

    // 全量命令表:help 这类要列清单的命令从这儿读
    public Dictionary<string, CommandInfo> Commands { get; } = commands;

    // -- 选项:同键可重复 = 数组(--items=a --items=b 逐个进袋),Runner 按动作方法的参数名
    // 绑定,绑完即弃;未认领的键报 unknown option
    internal Dictionary<string, List<string>> Options { get; } = options;

    // 吃头:取走并移除剩余裸词的第一个;没有词给 null——零词意味着什么是 dispatch 的决策
    internal string? PopWord()
    {
        if (PeekWord() is not { } word) return null;
        words.RemoveAt(0);
        return word;
    }

    // 看头不吃:剩余裸词的第一个,没有给 null——下钻要先认头是不是子命令名再决定吃不吃
    internal string? PeekWord()
    {
        return words.Count > 0 ? words[0] : null;
    }

    // 按名字查命令表(表在扫描侧建,比较器已忽略大小写,与下钻/动作名同一口径)
    internal CommandInfo? FindCommand(string name)
    {
        return Commands.TryGetValue(name, out var cmd) ? cmd : null;
    }

    // 往选项袋里补值:help 的分发翻译把路径裸词转成 --commands(见 Aix.Run)。
    // 走 Options 属性而非主构造参数:参数再被方法体捕获会和属性初始化存两份(CS9124)
    internal void AddOption(string key, string val)
    {
        if (!Options.TryGetValue(key, out var list))
        {
            list = [];
            Options[key] = list;
        }

        list.Add(val);
    }
}
