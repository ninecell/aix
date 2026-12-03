using Aix.Cmd;

namespace Aix.Cmd.Tests;

// 违约命令夹具:都带 [Command](真命令的写法),各犯一条契约。整份扫描测试拿它验"认得出的进表、违约的各记一条问题,
// 不因一个坏类停下";契约一条占一个类。Resolve 遇到第一条违约就抛,所以每个类只犯一条
public static class BrokenCommandFixtures
{
    // 名字带空白:命令路径按空格分段,名字里有空格没法和路径自洽
    [Command("has space")]
    public sealed class SpaceName(Context ctx) : Command(ctx)
    {
        [Action(true)]
        public int Run() => 0;
    }

    // 空名字:敲不出来,也拼不进命令路径
    [Command("")]
    public sealed class EmptyName(Context ctx) : Command(ctx)
    {
        [Action(true)]
        public int Run() => 0;
    }

    // 分组容器与它的嵌套子命令(两个都合法),给下面那个"嵌套与 Parent 打架"的类当外层
    [Command("root-a")]
    public static class RootA
    {
        [Command("root-b")]
        public sealed class RootB(Context ctx) : Command(ctx)
        {
            [Action(true)]
            public int Run() => 0;
        }

        // 嵌套在 RootA 里,Parent 却指向 RootB:两个事实源打架
        [Command("conflict", Parent = typeof(RootB))]
        public sealed class Conflict(Context ctx) : Command(ctx)
        {
            [Action(true)]
            public int Run() => 0;
        }
    }

    // 抽象类:带动作却造不出实例
    [Command("abstract-demo")]
    public abstract class AbstractDemo(Context ctx) : Command(ctx)
    {
        [Action(true)]
        public abstract int Run();
    }

    // 开放泛型:命令行没有能递类型参数的形态,造不出实例
    [Command("generic-demo")]
    public sealed class OpenGeneric<T>(Context ctx) : Command(ctx)
    {
        [Action(true)]
        public int Run() => 0;
    }

    // 嵌在开放泛型里的命令:自己不是泛型定义,类型参数来自外层类,照样造不出实例。
    // 外层类不带 [Command],只是放素材的壳
    public static class GenericHolder<T>
    {
        [Command("nested-generic-demo")]
        public sealed class NestedGeneric(Context ctx) : Command(ctx)
        {
            [Action(true)]
            public int Run() => 0;
        }
    }

    // 没继承 Command:造出实例也没法按基类调用
    [Command("orphan-demo")]
    public sealed class NotCommand
    {
        // 构造函数照常收 Context:只犯没继承这一条
        public NotCommand(Context ctx) { }

        [Action(true)]
        public int Run() => 0;
    }

    // 构造函数是私有的:执行器递不进 Context
    [Command("no-ctor-demo")]
    public sealed class WrongCtor : Command
    {
        private WrongCtor(Context ctx) : base(ctx)
        {
        }

        [Action(true)]
        public int Run() => 0;
    }

    // 泛型动作方法:执行侧定不了泛型参数
    [Command("generic-action-demo")]
    public sealed class GenericAction(Context ctx) : Command(ctx)
    {
        [Action(true)]
        public int Run<T>(int x) => 0;
    }

    // 动作不返回退出码
    [Command("void-action-demo")]
    public sealed class VoidAction(Context ctx) : Command(ctx)
    {
        [Action(true)]
        public void Run()
        {
        }
    }

    // 同名动作(重载):命令行分不出
    [Command("dup-action-demo")]
    public sealed class DupActions(Context ctx) : Command(ctx)
    {
        [Action(true)]
        public int Run() => 0;

        [Action(false)]
        public int Run(int x) => 0;
    }

    // 仅大小写不同的动作名:忽略大小写的命令行里是同一个词
    [Command("dup-case-action-demo")]
    public sealed class DupCaseActions(Context ctx) : Command(ctx)
    {
        [Action(true)]
        public int Run() => 0;

        [Action(false)]
        public int RUN() => 0;
    }

    // 两个默认动作:裸调用不知道跑哪个。Beta 故意写在 Alpha 前面:报错里的清单按名字排,不跟声明顺序
    [Command("two-defaults-demo")]
    public sealed class TwoDefaults(Context ctx) : Command(ctx)
    {
        [Action(true)]
        public int Beta() => 0;

        [Action(true)]
        public int Alpha() => 0;
    }

    // 仅大小写不同的参数名:--key 不分大小写,抢同一个键
    [Command("dup-param-demo")]
    public sealed class DupParams(Context ctx) : Command(ctx)
    {
        [Action(true)]
        public int Run(int x, int X) => 0;
    }

    // 参数类型没有命令行形态
    [Command("uri-action-demo")]
    public sealed class UriAction(Context ctx) : Command(ctx)
    {
        [Action(true)]
        public int Run(System.Uri u) => 0;
    }

    // 多维数组没有命令行形态(一维数组走重复键)
    [Command("grid-action-demo")]
    public sealed class GridAction(Context ctx) : Command(ctx)
    {
        [Action(true)]
        public int Run(int[,] grid) => 0;
    }

    // 交错数组(数组的数组)没有命令行形态:报错报的是参数自己的类型,不是元素类型
    [Command("jagged-action-demo")]
    public sealed class JaggedAction(Context ctx) : Command(ctx)
    {
        [Action(true)]
        public int Run(int[][] grid) => 0;
    }
}
