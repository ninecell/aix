namespace Aix.Cli.Commands;

#region command related attributes

// 将一个类标记为 aix 命令:命令名必填,get-only 堵死命名参数二次赋值。
// 类里的 [Action] 方法即命令的动作,方法参数即命令行选项。
// 示例:
// [Command("user", Desc = "user operations")]
// public sealed class User(Context ctx) : Command(ctx)
// {
//     [Action(false, Desc = "踢人下线")]
//     public Task<int> Kickoff([Desc("user id")] int userid) => ...;
//
//     [Action(true)]
//     public int Run() => 0;   // 默认动作:裸 aix user 时执行
// }
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class CommandAttribute(string name) : Attribute
{
    // command name, unique;get-only:只能走构造参数,堵死命名参数二次赋值
    public string Name { get; } = name;

    // command desc
    public string Desc { get; set; } = "";
}

// 将一个 [Command] 类的方法标记为 action:命令行第二个裸词按方法名匹配(忽略大小写);
// 构造参数标记是否默认动作——默认动作每类至多一个,裸调用(不带动作词)时执行
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class ActionAttribute(bool def) : Attribute
{
    // 标记是否该方法是 command 的默认 action
    public bool Default { get; } = def;

    // action 描述
    public string Desc { get; set; } = "";
}

// 给方法参数(即命令行选项)添加说明;选项的名字/类型/默认值来自参数声明自身
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class DescAttribute(string value) : Attribute
{
    // 参数描述,会出现在 action 的帮助文档中
    public string Value { get; } = value;
}

#endregion

#region command related meta data

// 方法参数信息:Name=参数名(即选项名),Type=string/int/float/bool(bool 即开关,不带值),Desc 来自 [Desc],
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

// 命令信息:扫描世界的全部产出,只装字符串,Actions 已按名字排序
public sealed record CommandInfo(
    string Name,
    string TypeName,
    string DllPath,
    string Desc,
    List<ActionInfo> Actions);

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
