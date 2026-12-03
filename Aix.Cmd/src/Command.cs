namespace Aix.Cmd;

#region command related meta data

// 命令信息:扫描世界的全部产出,只装字符串,Actions/Subs 已按名字排序。
// 命令是一棵树:子命令住父节点的 Subs 里,根命令住扫描返回的根表里。
// 是 class 不是 record:建树要往身上挂 Subs、回填 Path(可变),record 的值相等把
// 正文属性也算进哈希——对象进了哈希容器后再改属性就失联(实测),可变节点要引用语义
public sealed class CommandInfo(
    // 命令的名字
    string name,
    // 命令所在模块的类名
    string classname,
    // 命令描述
    string desc,
    // 命令包含的 action 列表
    IReadOnlyList<ActionInfo> actions)
{
    // 子命令表:建树时经 AddSub/SortSubs 在内部改,对外只给只读的 Subs
    private readonly List<CommandInfo> _subs = [];

    public string Name { get; } = name;

    public string Classname { get; } = classname;

    public string Desc { get; } = desc;

    // 动作表:扫描时排好序就不再变,对外只读
    public IReadOnlyList<ActionInfo> Actions { get; } = actions;

    // 父命令类的 FullName,建树用(嵌套=最近带 [Command] 的外层类,Parent=另一条来路);null = 根命令
    internal string? ParentType { get; init; }

    // 所在程序集的简单名:分辨"同一条命令登记了两次(aix.dll 里的命令:入口先登记一次,扫描 exe 旁目录时又一次)"与"不同程序集撞类名"用(命令身份的一部分,见 Equals);
    // 建树时也靠它判断子命令是不是别的程序集挂过来的(见 Extensible)
    public string AsmName { get; init; } = "";

    // 别的程序集能否往它下面挂子命令(来自 [Command] 的 Extensible,默认开放)
    internal bool Extensible { get; init; } = CommandAttribute.DefaultExtensible;

    // 子命令:空 = 叶子命令(直接挑动作执行);对外只读
    public IReadOnlyList<CommandInfo> Subs => _subs;

    // 整条命令就是单个默认动作:裸敲即跑,动作词永远不用敲。help/version 自己就长这样
    public bool Sole => Subs.Count == 0 && Actions.Count == 1 && Actions[0].Default;

    // 从根到本节点的完整路径(如 "admin sys"):help 查找与错误提示都用它,根节点等于 Name
    public string Path { get; internal set; } = "";

    // 挂一个子命令;整棵树建好之后子命令表不再变
    internal void AddSub(CommandInfo sub)
    {
        _subs.Add(sub);
    }

    // 子命令按名字排序,规则与动作表相同(Ordinal)
    internal void SortSubs()
    {
        _subs.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
    }

    public override string ToString()
    {
        return $"{{Name:{Name}, Type:{Classname}, Desc:{Desc}}}";
    }

    // 命令身份 = 名字 + 类名 + 所在程序集,不比文件路径:
    // 同一个程序集换个路径写法(短路径、大小写),仍是同一条命令
    private bool Equals(CommandInfo other)
    {
        return Name == other.Name && Classname == other.Classname && AsmName == other.AsmName;
    }

    public override bool Equals(object? obj)
    {
        return ReferenceEquals(this, obj) || (obj is CommandInfo other && Equals(other));
    }

    public override int GetHashCode()
    {
        return HashCode.Combine(Name, Classname, AsmName);
    }

    // 重名报错的句子,建树与登记根命令共用这一份:两个类名都报出来——只报一个看不出是哪两份。
    // 命令名取两个拼写里 ordinal 小的那个、两个类名按类名排好:谁先谁后原本跟着收集表的枚举顺序,
    // 排过报错文本才稳定、可以逐字断言。parent 非空 = 子命令重名,句子里带上父命令名
    internal static string DuplicateMessage(string kind, CommandInfo a, CommandInfo b, CommandInfo? parent)
    {
        var shown = string.CompareOrdinal(a.Name, b.Name) <= 0 ? a.Name : b.Name;
        var under = parent is null ? "" : $" under '{parent.Name}'";
        var classes = new[] { a.Classname, b.Classname }.OrderBy(c => c, StringComparer.Ordinal);
        return $"duplicate {kind} '{shown}'{under} found in {string.Join(" and ", classes)}";
    }
}

#endregion

// 所有 command 的基类:把执行器造实例时递进来的 Context 收下来给动作方法用,
// 再给子类两条输出能力——动作方法里裸调 WriteLine/WriteError 即可,不用摸静态类
public abstract class Command(Context ctx)
{
    // 正常
    public const int Ok = 0;

    // 命令错误
    public const int Error = 1;

    // 用法错误
    public const int Invalid = 2;

    protected readonly Context Context = ctx;

    // 命令的输出能力:执行结果走 WriteLine(stdout),出错走 WriteError(stderr);
    // 经 Logger 输出,与程序入口一侧(报错收口、banner)同一条通道
    public static void WriteLine(string? txt = null)
    {
        Logger.WriteLine(txt);
    }

    public static void WriteError(string? txt = null)
    {
        Logger.WriteError(txt);
    }
}
