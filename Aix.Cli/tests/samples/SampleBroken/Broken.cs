using Aix.Cmd;

namespace SampleBroken;

// 使用不支持的 Uri 参数，验证扫描会报告参数类型错误并阻止启动。
// 说明：这些无效声明放在独立程序集中，测试按路径读取并按完整类名核对错误。
[Command("broken-demo")]
public sealed class Broken(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Run(Uri address)
    {
        return 0;
    }
}

// 使用含空格的命令名，验证扫描会拒绝无法区分路径层级的名称。
[Command("has space")]
public sealed class SpaceName(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Run() => 0;
}

// 使用空命令名，验证扫描不会接受空的路径段。
[Command("")]
public sealed class EmptyName(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Run() => 0;
}

// 提供两个合法的父命令候选，供嵌套关系与 Parent 冲突的样例使用。
[Command("root-a")]
public static class RootA
{
    [Command("root-b")]
    public sealed class RootB(CommandContext ctx) : Command(ctx)
    {
        [Action(Default = true)]
        public int Run() => 0;
    }

    // 将命令嵌套在 RootA 中却指定 RootB 为父命令，验证扫描会报告冲突。
    [Command("conflict", Parent = typeof(RootB))]
    public sealed class Conflict(CommandContext ctx) : Command(ctx)
    {
        [Action(Default = true)]
        public int Run() => 0;
    }
}

// 在抽象类中声明动作，验证扫描会拒绝无法实例化的命令。
[Command("abstract-demo")]
public abstract class AbstractDemo(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public abstract int Run();
}

// 用开放泛型声明命令，验证缺少具体类型参数时不能执行动作。
[Command("generic-demo")]
public sealed class OpenGeneric<T>(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Run() => 0;
}

// 提供带类型参数的外层类，验证嵌套命令也会受外层泛型参数影响。
// 说明：外层类本身不是命令。
public static class GenericHolder<T>
{
    [Command("nested-generic-demo")]
    public sealed class NestedGeneric(CommandContext ctx) : Command(ctx)
    {
        [Action(Default = true)]
        public int Run() => 0;
    }
}

// 声明未继承 Command 的命令，验证扫描会检查基类。
[Command("orphan-demo")]
public sealed class NotCommand
{
    // 提供签名正确的构造函数，排除构造函数不匹配的影响。
    public NotCommand(CommandContext ctx) { }

    [Action(Default = true)]
    public int Run() => 0;
}

// 只提供私有构造函数，验证命令必须有接收 CommandContext 的公共构造函数。
[Command("no-ctor-demo")]
public sealed class WrongCtor : Command
{
    private WrongCtor(CommandContext ctx) : base(ctx)
    {
    }

    [Action(Default = true)]
    public int Run() => 0;
}

// 用泛型方法声明动作，验证扫描会拒绝需要指定类型参数的方法。
[Command("generic-action-demo")]
public sealed class GenericAction(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Run<T>(int x) => 0;
}

// 用无返回值的方法声明动作，验证动作必须返回退出码。
[Command("void-action-demo")]
public sealed class VoidAction(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public void Run()
    {
    }
}

// 用整数数组接收原始参数，验证 Raw 动作只接受 string[]。
[Command("raw-type-demo")]
public sealed class RawType(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true, Raw = true)]
    public int Run(int[] args) => 0;
}

// 在原始参数后添加普通选项，验证 Raw 动作只能有一个参数。
[Command("raw-extra-demo")]
public sealed class RawExtra(CommandContext ctx) : Command(ctx)
{
    [Action(Raw = true)]
    public int Run(string[] args, bool verbose) => 0;
}

// 将两个同名重载都声明为具名动作，验证扫描会报告重名。
[Command("dup-action-demo")]
public sealed class DupActions(CommandContext ctx) : Command(ctx)
{
    [Action]
    public int Run() => 0;

    [Action]
    public int Run(int x) => 0;
}

// 声明名称仅大小写不同的具名动作，验证忽略大小写后仍需唯一。
[Command("dup-case-action-demo")]
public sealed class DupCaseActions(CommandContext ctx) : Command(ctx)
{
    [Action]
    public int Run() => 0;

    [Action]
    public int RUN() => 0;
}

// 声明两个默认动作，验证错误提示中的动作名不受声明顺序影响。
// 说明：特意先声明 Beta，按名称排序后应报告 Alpha。
[Command("two-defaults-demo")]
public sealed class TwoDefaults(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Beta() => 0;

    [Action(Default = true)]
    public int Alpha() => 0;
}

// 同时声明重名的具名动作和两个默认动作，验证优先报告多个默认动作。
// 说明：两个同名默认重载不能合并为一个动作。
[Command("overloaded-defaults-demo")]
public sealed class OverloadedDefaults(CommandContext ctx) : Command(ctx)
{
    [Action]
    public int Show() => 0;

    [Action]
    public int Show(int x) => 0;

    [Action(Default = true)]
    public int Run() => 0;

    [Action(Default = true)]
    public int Run(int x) => 0;
}

// 使用仅大小写不同的参数名，验证扫描会报告选项重名。
[Command("dup-param-demo")]
public sealed class DupParams(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Run(int x, int X) => 0;
}

// 使用多维数组参数，验证重复选项只能表示一维数组。
[Command("grid-action-demo")]
public sealed class GridAction(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Run(int[,] grid) => 0;
}

// 使用交错数组参数，验证错误信息显示完整的参数类型，而不是元素类型。
[Command("jagged-action-demo")]
public sealed class JaggedAction(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Run(int[][] grid) => 0;
}
