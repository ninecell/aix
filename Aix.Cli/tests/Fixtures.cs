using System.Globalization;
using Aix.Cmd;

namespace Aix.Cli.Tests;

// 夹具:只活在测试 dll 里的样例命令。aix 启动时扫 exe 旁目录(测试进程里 = 测试输出目录)把它们发现出来,
// 扫描 + 执行两用,须 public 可构造;动作方法体写得能在输出里认出来,测试按 stdout 断言。
// 违约命令夹具与本工程隔离，否则正常命令也会在部署扫描时报错
public static class Fixtures
{
    [Command("start-demo", Desc = "演示命令")]
    public sealed class CmdFull(CommandContext ctx) : Command(ctx)
    {
        [Action("默认动作", Default = true)]
        public int Run([Desc("节点名")] string node = "game", int port = 3600, bool debug = false)
        {
            WriteLine($"run node={node} port={port} debug={debug}");
            return 0;
        }

        [Action("踢人下线")]
        public Task<int> Kickoff(int userid)
        {
            WriteLine($"kickoff {userid}");
            return Task.FromResult(0);
        }

        // 演示运行错:动作执行中抛异常,由入口(Aix.Main)兜底收口
        [Action]
        public int Boom()
        {
            throw new InvalidOperationException("boom");
        }

        // 演示多行的运行错:消息里带换行(长得和扫描的问题清单一样),类型名不能因此被吃掉
        [Action]
        public int BoomLines()
        {
            throw new InvalidOperationException("boom line 1\nboom line 2");
        }
    }

    // 模拟接手启动信息后长期运行的命令。动作本身不跨 await 保存启动信息。
    [Command("startup")]
    internal sealed class Startup(CommandContext ctx) : Command(ctx)
    {
        internal static Func<CommandContext, Task<int>>? Start { get; set; }

        [Action(Default = true)]
        public Task<int> Run() => Start?.Invoke(CommandContext) ?? Task.FromResult(Error);
    }

    [Command("bare")]
    public sealed class CmdBare(CommandContext ctx) : Command(ctx)
    {
        [Action(Default = true)]
        public int Run()
        {
            return 0;
        }
    }

    // 两个动作都没标默认:裸调用会报"缺动作词"并附用法页(用法错场景)
    [Command("no-default", Desc = "无默认动作")]
    public sealed class CmdNoDefault(CommandContext ctx) : Command(ctx)
    {
        [Action("动作甲")]
        public int Alpha()
        {
            return 0;
        }

        [Action("动作乙")]
        public int Beta()
        {
            return 0;
        }
    }

    // string[] 数组选项夹具:值走重复键 --words=a --words=b
    [Command("words-demo")]
    public sealed class CmdWords(CommandContext ctx) : Command(ctx)
    {
        [Action("回声", Default = true)]
        public int Echo([Desc("名字")] string name, [Desc("剩余词")] params string[] words)
        {
            WriteLine($"echo name={name} words={string.Join(",", words)}");
            return 0;
        }
    }

    // 类型面夹具:enum/long/double 三种参数;ratio 用不变文化打印,断言不被机器区域带偏
    [Command("types-demo")]
    public sealed class CmdTypes(CommandContext ctx) : Command(ctx)
    {
        public enum Mode
        {
            Debug,
            Release
        }

        [Action("类型演示", Default = true)]
        public int Run(int[] ids, Mode mode = Mode.Release, long count = 2, double ratio = 0.5)
        {
            // ids 故意不带默认值:数组天然可选(没给 = 空数组),标量的"没默认值 = 必填"不适用于它
            WriteLine(
                $"mode={mode} count={count} ratio={ratio.ToString(CultureInfo.InvariantCulture)} ids={string.Join(",", ids)}");
            return 0;
        }
    }

    // 静态容器:纯分组节点,不带动作、永不实例化、没有构造函数。
    // 关了扩展(Extensible = false):只拦别的 dll 往它下面直接挂,同 dll 的 Parented 照样挂得上;
    // 不往下继承,它的子命令 leaf-a/leaf-b 仍是开放的
    [Command("group-demo", Desc = "分组", Extensible = false)]
    public static class Group
    {
        [Command("leaf-a", Desc = "叶子甲")]
        public sealed class LeafA(CommandContext ctx) : Command(ctx)
        {
            [Action("跑", Default = true)]
            public int Run()
            {
                WriteLine("leaf-a run");
                return 0;
            }
        }

        // 嵌套与 Parent 同时指向 Group，仍是同一个父命令。
        [Command("leaf-b", Parent = typeof(Group))]
        public sealed class LeafB(CommandContext ctx) : Command(ctx)
        {
            [Action(Default = true, Raw = true)]
            public int Run(string[] args)
            {
                return PrintArguments(CommandContext, args);
            }
        }
    }

    // 不住在 Group 身体里,靠 Parent 挂进它的树(跨 dll 挂树在同一个测试 dll 里的等价姿势)
    [Command("parented", Desc = "挂靠", Parent = typeof(Group))]
    public sealed class Parented(CommandContext ctx) : Command(ctx)
    {
        [Action]
        public int Run()
        {
            WriteLine("parented run");
            return 0;
        }
    }

    internal sealed class DerivedCommandContext(string[] args, Dictionary<string, CommandInfo> commands)
        : CommandContext(args, commands);

    // 构造函数抛异常夹具:Runner 造实例走反射,异常会被裹进 TargetInvocationException,
    // 须拆开还原成业务自己的异常(与动作里的异常同一处理)
    [Command("ctor-boom")]
    internal sealed class CmdCtorBoom : Command
    {
        public CmdCtorBoom(CommandContext ctx) : base(ctx)
        {
            throw new InvalidOperationException("ctor boom");
        }

        // 其他重载不是命令的构造契约。
        public CmdCtorBoom(DerivedCommandContext ctx) : base(ctx)
        {
            throw new InvalidOperationException("wrong constructor");
        }

        [Action]
        public int Run()
        {
            return 0;
        }
    }

    // 两个同名动作靠默认标记区分，未标注的重载不参与扫描和执行。
    [Command("overload")]
    public sealed class CmdOverload(CommandContext ctx) : Command(ctx)
    {
        public int Run(bool helper)
        {
            throw new InvalidOperationException("not an action");
        }

        [Action(Default = true)]
        public int Run()
        {
            WriteLine("plain run");
            return 0;
        }

        public static int Run(string helper)
        {
            return 0;
        }

        [Action("显式动作")]
        public int Run(int x)
        {
            WriteLine($"run x={x}");
            return 0;
        }
    }

    [Command("case-demo")]
    public sealed class CmdCaseOverload(CommandContext ctx) : Command(ctx)
    {
        [Action]
        public int RUN(int x)
        {
            return x;
        }

        [Action(Default = true)]
        public int Run()
        {
            return 0;
        }
    }

    // 普通容器:自己的动作与嵌套子命令并存(裸敲走默认动作,给了子命令名就下钻)
    [Command("mixed-demo", Desc = "混合")]
    public sealed class Mixed(CommandContext ctx) : Command(ctx)
    {
        [Action("容器自己的动作", Default = true)]
        public int Run()
        {
            WriteLine("mixed run");
            return 0;
        }

        [Command("inner", Desc = "内层")]
        public sealed class Inner(CommandContext ctx) : Command(ctx)
        {
            [Action(Default = true)]
            public int Run()
            {
                WriteLine("inner run");
                return 0;
            }
        }
    }

    // 一行一个带界标的参数：空串、重复值和参数边界都可在输出里断言。
    private static int PrintArguments(CommandContext ctx, string[] args)
    {
        foreach (var arg in args) ctx.WriteLine($"[{arg}]");
        return Command.Ok;
    }

    // 退出码夹具:动作返回的 int / Task<int> 就是退出码,0 以外的值原样往上传
    [Command("exit-demo", Desc = "退出码")]
    public sealed class CmdExit(CommandContext ctx) : Command(ctx)
    {
        // Forward 是显式动作；选中后才把后续词原样交给它。
        [Action(Raw = true)]
        public int Forward(string[] args)
        {
            return PrintArguments(CommandContext, args);
        }

        [Action]
        public int Bound(string[] args)
        {
            return PrintArguments(CommandContext, args);
        }

        [Action]
        public int Seven()
        {
            return 7;
        }

        [Action]
        public Task<int> Five()
        {
            return Task.FromResult(5);
        }
    }

    // 有子命令、动作又都不是默认动作:裸敲两条路都没选,报"要子命令或动作";敲的词两边都对不上就是敲错
    [Command("gate-demo", Desc = "二选一")]
    public sealed class Gate(CommandContext ctx) : Command(ctx)
    {
        [Action(Raw = true)]
        public int Kick(string[] args)
        {
            if (args is not [var id] || !id.StartsWith('#') || id.Length == 1)
                throw new UsageException("expected user id after '#'");
            WriteLine($"kickoff {id[1..]}");
            return Ok;
        }

        [Action("动作甲")]
        public int Alpha()
        {
            WriteLine("gate alpha");
            return 0;
        }

        [Action("动作乙")]
        public int Beta()
        {
            WriteLine("gate beta");
            return 0;
        }

        [Command("leaf-c", Desc = "叶子丙")]
        public sealed class LeafC(CommandContext ctx) : Command(ctx)
        {
            [Action(Default = true)]
            public int Run()
            {
                WriteLine("leaf-c run");
                return 0;
            }
        }
    }

    // 三层嵌套:下钻循环要走第二轮(根 → mid-demo → leaf-d)
    [Command("deep-demo", Desc = "三层")]
    public sealed class Deep(CommandContext ctx) : Command(ctx)
    {
        // Forward 与子命令并列，两条路径都要点名。
        [Action(Raw = true)]
        public int Forward(string[] args)
        {
            return PrintArguments(CommandContext, args);
        }

        [Command("mid-demo", Desc = "中层")]
        public static class Mid
        {
            [Command("leaf-d", Desc = "叶子丁")]
            public sealed class LeafD(CommandContext ctx) : Command(ctx)
            {
                [Action(Default = true)]
                public int Run()
                {
                    WriteLine("deep run");
                    return 0;
                }
            }
        }
    }

    // 子命令自带必填参数:缺了/敲错了选项,报错定位带子命令的完整路径
    [Command("svc-demo", Desc = "服务")]
    public static class Svc
    {
        // 普通类只组织代码：发现 Start 时越过 Middle，直接挂到 Svc 下。
        public static class Middle
        {
            [Command("start", Desc = "启动")]
            public sealed class Start(CommandContext ctx) : Command(ctx)
            {
                [Action(Default = true)]
                public int Run(int port)
                {
                    WriteLine($"svc start port={port}");
                    return 0;
                }
            }
        }
    }

    // 只有一个动作、又不是默认动作:动作词必须敲(与 bare 正相反)
    [Command("solo-demo", Desc = "单动作")]
    public sealed class CmdSolo(CommandContext ctx) : Command(ctx)
    {
        [Action("唯一动作")]
        public int Run(int x)
        {
            WriteLine($"solo x={x}");
            return 0;
        }
    }

    // 默认值为 null 的参数:可选,不给就按默认值绑 null(数组显式写 = null 也是 null,不是空数组)
    [Command("null-demo", Desc = "空默认")]
    public sealed class Nulls(CommandContext ctx) : Command(ctx)
    {
        [Action(Default = true)]
        public int Run([Desc("备注")] string? note = null, int[]? ids = null)
        {
            WriteLine($"null note={note ?? "<null>"} ids={(ids is null ? "<null>" : string.Join(",", ids))}");
            return 0;
        }
    }

    // 开关与浮点、枚举数组:bool 默认 true(不给就是开,--flag=false 才关);float 按不变文化解析;
    // 枚举数组走重复键,每个值按名字绑(大小写不敏感)。继承走业务基类(隔一跳也是命令)
    [Command("shape-demo", Desc = "形状")]
    public sealed class CmdShape(CommandContext ctx) : CommandBase(ctx)
    {
        public enum Color
        {
            Red,
            Blue
        }

        [Flags]
        public enum Features
        {
            None = 0,
            Fast = 1,
            Safe = 2
        }

        // 数组天然可选；组合枚举默认值没有对应的成员名，用法页显示底层数值。
        [Action(Default = true)]
        public int Run(Color[] colors, [Desc("开关")] bool flag = true, [Desc("比例")] float ratio = 0.5f,
            Features features = Features.Fast | Features.Safe)
        {
            WriteLine(
                $"flag={flag} ratio={ratio.ToString(CultureInfo.InvariantCulture)} colors={string.Join(",", colors)}");
            return 0;
        }
    }

    // 消息里带 Windows 行尾(\r\n)的运行错:入口按 \n 切行逐行写,行尾多出来的 \r 要削掉,不然每行后面跟着一个回车
    [Command("crlf-boom", Desc = "回车")]
    public sealed class CrlfBoom(CommandContext ctx) : Command(ctx)
    {
        [Action(Default = true)]
        public int Run()
        {
            throw new InvalidOperationException("line1\r\nline2");
        }
    }

    // 业务基类:自己不是命令(没标 [Command]),命令继承它,它再继承 Command
    public abstract class CommandBase(CommandContext ctx) : Command(ctx)
    {
    }
}
