namespace Aix.Cli.Core;

// 将一个类标记为 aix 命令:命令名必填,get-only 堵死命名参数二次赋值。
// 类里的 [Action] 方法即命令的动作,方法参数即命令行选项。
// 子命令两条来路(可以并存):
//   嵌套——子命令类声明在父命令类的身体里(同一个 dll 内);
//   Parent——显式指认父命令类,跨 dll 把命令挂到别的 dll 声明的树下。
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
//
// // 分组节点:不带动作就永不实例化,连构造函数都不用写
// [Command("admin", Desc = "server admin")]
// public static class Admin
// {
//     [Command("sys", Desc = "system information")]
//     public sealed class Sys(Context ctx) : Command(ctx) { ... }
// }
//
// // 业务 dll 里的命令挂到上面那棵 admin 树下
// [Command("player", Parent = typeof(Admin))]
// public sealed class Player(Context ctx) : Command(ctx) { ... }
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
public sealed class CommandAttribute(string name) : Attribute
{
    // command name;get-only:只能走构造参数,堵死命名参数二次赋值
    public string Name { get; } = name;

    // command desc
    public string Desc { get; set; } = "";

    // 父命令类型:跨 dll 挂子树用;同一个 dll 内直接嵌套声明,不用写这个。
    // 两条来路都给且不是同一个类 = 两个事实源打架,扫描期报错
    public Type? Parent { get; set; }
}

// 将一个 [Command] 类的方法标记为 action:命令路径后的首词按方法名匹配(忽略大小写);
// 构造参数标记是否默认动作——默认动作每类至多一个,裸调用(不带动作词)时执行;
// 唯一默认动作带尾参的叶子命令豁免:动作词可以不点,词全是数据(见 Runner.PickAction)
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
