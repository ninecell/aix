namespace Aix.Cli.Commands;

#region command related meta data

// 方法参数信息:Name=参数名(即选项名),Type=类型名(string/int/long/float/double/bool,bool 即开关,
// 不带值;枚举直接列合法值如 Debug|Release),Desc 来自 [Desc],
// Required=没有默认值即必填,Default=默认值的字符串形式("" = 默认为 null 或空串)。
// 只装字符串:MetadataLoadContext 的类型对象出不了扫描这扇门
public sealed record ArgInfo(string Name, string Desc, string Type, bool Required, string Default);

// 动作信息:Name=C# 方法名,Default=是否默认动作,Args 已按名字排序;
// Words=末参 string[] 的(参数名, 描述):动作词之后剩下的裸词全进它,动作没有这个口子则为 null
public sealed record ActionInfo(string Name, string Desc, List<ArgInfo> Args)
{
    public bool Default { get; internal set; }
    public (string Name, string Desc)? Words { get; internal set; }
}

// 命令信息:扫描世界的全部产出,只装字符串,Actions/Subs 已按名字排序。
// 命令是一棵树:子命令住父节点的 Subs 里,根命令住扫描返回的根表里。
// 是 class 不是 record:建树要往身上挂 Subs、回填 Path(可变),record 的值相等把
// 正文属性也算进哈希——对象进了哈希容器后再改属性就失联(实测),可变节点要引用语义
public sealed class CommandInfo(
    // 命令的名字
    string name,
    // 命令所在模块的类名
    string typeName,
    // 命令所在模块文件名
    string dll,
    // 命令描述
    string desc,
    // 命令包含的 action 列表
    List<ActionInfo> actions)
{
    public string Name { get; } = name;

    public string TypeName { get; } = typeName;

    public string Dll { get; } = dll;

    public string Desc { get; } = desc;

    public List<ActionInfo> Actions { get; } = actions;

    // 父命令类的 FullName,建树用(嵌套=最近带 [Command] 的外层类,Parent=另一条来路);null = 根命令
    internal string? ParentType { get; set; }

    // 所在程序集的简单名:收集期分辨"同一程序集的再一份拷贝"与"不同程序集撞类名"用
    internal string AsmName { get; set; } = "";

    // 子命令:空 = 叶子命令,走原来的单命令执行路径
    public List<CommandInfo> Subs { get; } = [];

    // 从根到本节点的完整路径(如 "admin sys"):help 查找与错误提示都用它,根节点等于 Name
    public string Path { get; internal set; } = "";
}

#endregion

// 所有 command 的基类:唯一的活儿是把 Runner 造实例时递进来的 Context 收下来,给动作方法用
public abstract class Command(Context ctx)
{
    // 正常
    public const int Ok = 0;

    // 命令错误
    public const int Err = 1;

    // 用法错误
    public const int Invalid = 2;

    protected readonly Context Context = ctx;
}
