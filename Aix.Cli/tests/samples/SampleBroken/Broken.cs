using Aix.Cmd;

namespace SampleBroken;

// 违约样例命令: 动作参数的类型不在支持面上(没有对应的命令行形态), 被扫描到时记一条问题、aix 不启动。
// 测试按路径读本工程的编译产物, 不引用程序集: 句子里的类全名在测试里写死
[Command("broken-demo")]
public sealed class Broken(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Run(Uri address)
    {
        return 0;
    }
}

// 名字带空白:命令路径按空格分段,名字里有空格没法和路径自洽
[Command("has space")]
public sealed class SpaceName(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Run() => 0;
}

// 空名字:敲不出来,也拼不进命令路径
[Command("")]
public sealed class EmptyName(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Run() => 0;
}

// 分组容器与它的嵌套子命令(两个都合法),给下面那个"嵌套与 Parent 打架"的类当外层
[Command("root-a")]
public static class RootA
{
    [Command("root-b")]
    public sealed class RootB(CommandContext ctx) : Command(ctx)
    {
        [Action(Default = true)]
        public int Run() => 0;
    }

    // 嵌套在 RootA 里,Parent 却指向 RootB:两个事实源打架
    [Command("conflict", Parent = typeof(RootB))]
    public sealed class Conflict(CommandContext ctx) : Command(ctx)
    {
        [Action(Default = true)]
        public int Run() => 0;
    }
}

// 抽象类:带动作却造不出实例
[Command("abstract-demo")]
public abstract class AbstractDemo(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public abstract int Run();
}

// 开放泛型:命令行没有能递类型参数的形态,造不出实例
[Command("generic-demo")]
public sealed class OpenGeneric<T>(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Run() => 0;
}

// 嵌在开放泛型里的命令:自己不是泛型定义,类型参数来自外层类,照样造不出实例。
// 外层类不带 [Command],只是放素材的壳
public static class GenericHolder<T>
{
    [Command("nested-generic-demo")]
    public sealed class NestedGeneric(CommandContext ctx) : Command(ctx)
    {
        [Action(Default = true)]
        public int Run() => 0;
    }
}

// 没继承 Command:造出实例也没法按基类调用
[Command("orphan-demo")]
public sealed class NotCommand
{
    // 构造函数照常收 Context:只犯没继承这一条
    public NotCommand(CommandContext ctx) { }

    [Action(Default = true)]
    public int Run() => 0;
}

// 构造函数是私有的:执行器递不进 Context
[Command("no-ctor-demo")]
public sealed class WrongCtor : Command
{
    private WrongCtor(CommandContext ctx) : base(ctx)
    {
    }

    [Action(Default = true)]
    public int Run() => 0;
}

// 泛型动作方法:执行侧定不了泛型参数
[Command("generic-action-demo")]
public sealed class GenericAction(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Run<T>(int x) => 0;
}

// 动作不返回退出码
[Command("void-action-demo")]
public sealed class VoidAction(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public void Run()
    {
    }
}

// Raw 只接收一个 string[]，既不转换其他数组，也不能混入普通选项。
[Command("raw-type-demo")]
public sealed class RawType(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true, Raw = true)]
    public int Run(int[] args) => 0;
}

[Command("raw-extra-demo")]
public sealed class RawExtra(CommandContext ctx) : Command(ctx)
{
    [Action(Raw = true)]
    public int Run(string[] args, bool verbose) => 0;
}

// 同名动作(重载):命令行分不出
[Command("dup-action-demo")]
public sealed class DupActions(CommandContext ctx) : Command(ctx)
{
    [Action]
    public int Run() => 0;

    [Action]
    public int Run(int x) => 0;
}

// 仅大小写不同的动作名:忽略大小写的命令行里是同一个词
[Command("dup-case-action-demo")]
public sealed class DupCaseActions(CommandContext ctx) : Command(ctx)
{
    [Action]
    public int Run() => 0;

    [Action]
    public int RUN() => 0;
}

// 两个默认动作:裸调用不知道跑哪个。Beta 故意写在 Alpha 前面:报错里的清单按名字排,不跟声明顺序
[Command("two-defaults-demo")]
public sealed class TwoDefaults(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Beta() => 0;

    [Action(Default = true)]
    public int Alpha() => 0;
}

// 显式动作也重名时，仍先报多个默认动作，不能按同名合并两个默认重载。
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

// 仅大小写不同的参数名:--key 不分大小写,抢同一个键
[Command("dup-param-demo")]
public sealed class DupParams(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Run(int x, int X) => 0;
}

// 多维数组没有命令行形态(一维数组走重复键)
[Command("grid-action-demo")]
public sealed class GridAction(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Run(int[,] grid) => 0;
}

// 交错数组(数组的数组)没有命令行形态:报错报的是参数自己的类型,不是元素类型
[Command("jagged-action-demo")]
public sealed class JaggedAction(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Run(int[][] grid) => 0;
}
