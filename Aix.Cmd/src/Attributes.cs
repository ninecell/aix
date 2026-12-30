namespace Aix.Cmd;

// 将类声明为命令，并指定命令名。
// 注意：带动作的命令类必须可实例化、继承 Command，并提供仅接收一个 CommandContext 的公共构造函数。
// 说明：用 [Action] 标记动作方法。选项来自方法参数或一个 [Options] 对象，也可以用 Raw 接收原始参数。
// 子命令可以嵌套在父命令类中，也可以用 Parent 指定父命令。跨程序集指定时，父命令必须允许扩展。
// 示例：
// [Command("user", Desc = "user operations")]
// public sealed class User(CommandContext ctx) : Command(ctx)
// {
//     [Action("踢人下线")]
//     public Task<int> Kickoff([Desc("user id")] int userid) => ...;
//     [Action(Default = true)]
//     public int Run() => 0;   // 输入 aix user 时执行。
// }
// 没有动作的命令只用于对子命令分组，可以声明为静态类。
// [Command("admin", Desc = "server admin")]
// public static class Admin
// {
//     [Command("sys", Desc = "system information")]
//     public sealed class Sys(CommandContext ctx) : Command(ctx) { ... }
// }
// 也可以从其他程序集为 admin 添加子命令。
// [Command("player", Parent = typeof(Admin))]
// public sealed class Player(CommandContext ctx) : Command(ctx) { ... }
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class CommandAttribute(string name) : Attribute
{
    // 命令行中使用的命令名。
    // 注意：名称不能为空或含空白字符。忽略大小写后，名称不能与同级命令或父命令的具名动作重名。
    public string Name { get; } = name;

    // 帮助页显示的命令说明。
    public string Desc { get; set; } = "";

    // 指定父命令的类型。
    // 注意：若外层类中也有命令，Parent 必须指向最近的外层命令，否则扫描会报错。
    public Type? Parent { get; set; }

    // 是否允许其他程序集为此命令添加直接子命令。
    // 说明：默认允许。此设置不影响同一程序集中的子命令，也不会由子命令继承。
    public bool Extensible { get; set; } = DefaultExtensible;

    // 是否由默认动作接收并转发子命令及其参数。
    // 注意：必须声明默认 Raw 动作。除非首个参数匹配本命令的具名动作，否则剩余输入全部原样传入，不检查子命令名。
    public bool ForwardChildren { get; set; }

    // 未指定 Extensible 时是否允许跨程序集扩展。
    // 说明：未显式指定的命名参数不会写入元数据，扫描时也使用此默认值。
    public const bool DefaultExtensible = true;
}

// 将方法声明为命令动作。
// 注意：动作必须是命令类直接声明的公共非泛型实例方法，返回 int 或 Task<int>。
[AttributeUsage(AttributeTargets.Method, Inherited = false)]
public sealed class ActionAttribute(string desc = "") : Attribute
{
    // 帮助页显示的动作说明。
    public string Desc { get; } = desc;

    // 是否在省略动作名时执行此动作。
    // 注意：每个命令最多有一个默认动作。只有非默认动作按方法名调用，匹配时不区分大小写。
    public bool Default { get; set; }

    // 是否原样接收剩余参数，不按选项绑定。
    // 注意：方法必须且只能接收一个 string[] 参数。除非启用 ForwardChildren，默认 Raw 动作不能与其他动作或子命令并存。
    public bool Raw { get; set; }
}

// 将类或结构体声明为一组选项，用构造函数的参数定义各选项。
// 注意：该类型必须恰有一个公共实例构造函数，且必须带参数，不能嵌套其他选项对象。
// 动作只能接收这一个选项对象，必须按值传递且不能省略。
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class OptionsAttribute : Attribute
{
}

// 为动作方法或选项构造函数的参数添加帮助说明。
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class DescAttribute(string value) : Attribute
{
    // 帮助页显示的选项说明。
    public string Value { get; } = value;
}
