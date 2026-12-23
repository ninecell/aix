namespace Aix.Cmd;

// 动作名就是声明它的方法名；Args 只描述由执行器绑定的命令行选项。
public sealed record ActionInfo
{
    public ActionInfo(string name, string desc, IReadOnlyList<ArgInfo> args)
    {
        Name = name;
        Desc = desc;
        Args = [.. args];
    }

    public string Name { get; }
    public string Desc { get; }
    public IReadOnlyList<ArgInfo> Args { get; }
    public bool Default { get; init; }
    public bool Host { get; init; }

    // 原始尾参不属于选项，Raw 动作的 Args 为空。
    public bool Raw { get; init; }
}
