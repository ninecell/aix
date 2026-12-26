namespace Aix.Cmd;

// 描述命令的一个动作及其命令行选项。
public sealed record ActionInfo
{
    // 根据方法名、说明和选项列表创建动作描述。
    public ActionInfo(string name, string desc, IReadOnlyList<ArgInfo> args)
    {
        Name = name;
        Desc = desc;
        Args = [.. args];
    }

    // 声明动作的方法名。
    public string Name { get; }
    // 帮助页显示的动作说明。
    public string Desc { get; }
    // 此动作按名称绑定的命令行选项。
    public IReadOnlyList<ArgInfo> Args { get; }
    // 是否在省略动作名时执行。
    public bool Default { get; init; }

    // 是否原样接收剩余参数。
    // 说明：原样接收时不绑定选项，Args 为空。
    public bool Raw { get; init; }
}
