using System.Collections.Immutable;

namespace Aix.Cmd;

// 动作名就是声明它的方法名；参数描述命令行上可以填写的选项。
public sealed record ActionInfo
{
    public ActionInfo(string name, string desc, IReadOnlyList<ArgInfo> args)
    {
        Name = name;
        Desc = desc;
        Args = args.ToImmutableArray();
    }

    public string Name { get; }
    public string Desc { get; }
    public IReadOnlyList<ArgInfo> Args { get; }
    public bool Default { get; init; }
}
