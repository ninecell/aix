using System.Globalization;
using Aix.Cmd;

namespace Aix.Cli.Tests;

// 提供命令扫描和执行测试共用的有效命令样例。
// 说明：各动作通过输出和退出码区分执行结果。无效声明放在独立的样例程序集中，以免阻止正常启动。
public static class Fixtures
{
    // 用同一命令的默认动作和具名动作，验证各自的选项绑定和错误提示。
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

        // 抛出单行异常，验证入口能报告原始错误。
        [Action]
        public int Boom()
        {
            throw new InvalidOperationException("boom");
        }

        // 抛出多行异常，验证错误信息仍包含异常类型名。
        [Action]
        public int BoomLines()
        {
            throw new InvalidOperationException("boom line 1\nboom line 2");
        }
    }

    // 模拟切换程序集集合后仍在运行的命令。
    // 注意：等待期间不能保留旧集合的引用，否则无法判断命令执行器是否阻止了回收。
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

    // 提供两个具名动作，验证省略动作名时会提示选择动作并附上用法。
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

    // 接收重复指定的 --words 选项，验证数组元素的顺序和边界。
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

    // 验证枚举和数值选项的转换规则，包括如何将重复的 --ids 选项绑定为整数数组。
    // 说明：按固定区域格式输出 ratio，避免测试结果受系统区域设置影响。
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
            // ids 未声明默认值，用于区分数组和标量的必填规则。
            WriteLine(
                $"mode={mode} count={count} ratio={ratio.ToString(CultureInfo.InvariantCulture)} ids={string.Join(",", ids)}");
            return 0;
        }
    }

    // 提供只包含子命令的静态分组，验证它无需构造函数。
    // 说明：禁止跨程序集扩展不影响同一程序集中的 Parented，也不改变子命令自身的扩展设置。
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

        // 验证嵌套关系和 Parent 同时指向 Group 时只登记一次子命令。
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

    // 通过 Parent 将独立声明的命令归入 Group，验证它不再作为根命令出现。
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

    // 声明包含 build 子命令的 game 分组，验证帮助页能按完整路径区分它与内置 build。
    [Command("game")]
    public static class Game
    {
        [Command("build")]
        public sealed class Build(CommandContext ctx) : Command(ctx)
        {
            [Action]
            public int Publish() => Ok;
        }
    }

    // 提供派生的命令上下文，验证构造函数选择不随实参类型变化。
    internal sealed class DerivedCommandContext(string[] args) : CommandContext(args);

    // 在命令构造函数中抛出异常，验证错误信息保留原始异常而不是反射调用的包装异常。
    [Command("ctor-boom")]
    internal sealed class CmdCtorBoom : Command
    {
        public CmdCtorBoom(CommandContext ctx) : base(ctx)
        {
            throw new InvalidOperationException("ctor boom");
        }

        // 提供派生上下文重载，验证执行器只选择接收 CommandContext 的构造函数。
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

    // 提供同名的默认动作和具名动作，验证未标记的重载不参与扫描和执行。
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

    // 提供名称仅大小写不同的默认动作和具名动作，验证执行时能找到对应的方法。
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

    // 提供同时带有默认动作和嵌套子命令的父命令，验证两种调用路径互不干扰。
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

    // 逐行输出带边界标记的原始参数，以便检查空字符串、重复值和参数边界。
    private static int PrintArguments(CommandContext ctx, string[] args)
    {
        foreach (var arg in args) ctx.WriteLine($"[{arg}]");
        return Command.Ok;
    }

    // 提供同步和异步动作，验证非零退出码原样返回。
    [Command("exit-demo", Desc = "退出码")]
    public sealed class CmdExit(CommandContext ctx) : Command(ctx)
    {
        // 验证选定 Forward 后，即使参数与同级动作同名，也会原样传入。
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

    // 提供没有默认动作的父命令，验证缺少或找不到名称时同时提示子命令和动作。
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

    // 提供三层嵌套命令，验证执行和帮助都能逐级找到叶子命令。
    [Command("deep-demo", Desc = "三层")]
    public sealed class Deep(CommandContext ctx) : Command(ctx)
    {
        // 接收原始参数，验证指定 Forward 后不再匹配同级子命令。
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

    // 提供带必填选项的子命令，验证绑定错误指向完整的子命令路径。
    [Command("svc-demo", Desc = "服务")]
    public static class Svc
    {
        // 在两级命令之间插入普通类，验证命令路径中不会出现 Middle。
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

    // 提供唯一的非默认动作，验证即使只有一个动作也必须指定动作名。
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

    // 为标量和数组显式指定 null 默认值，验证省略数组时不会改用空数组。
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

    // 提供通过基类间接继承 Command 的命令，验证布尔开关、浮点数和枚举数组的绑定。
    // 说明：开关默认开启，枚举数组按重复选项的顺序绑定，各元素按名称匹配且忽略大小写。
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

        // 输出开关、比例和颜色，验证省略数组或重复指定枚举选项时的绑定结果。
        // 说明：features 的组合默认值没有对应名称，帮助页应显示数字。
        [Action(Default = true)]
        public int Run(Color[] colors, [Desc("开关")] bool flag = true, [Desc("比例")] float ratio = 0.5f,
            Features features = Features.Fast | Features.Safe)
        {
            WriteLine(
                $"flag={flag} ratio={ratio.ToString(CultureInfo.InvariantCulture)} colors={string.Join(",", colors)}");
            return 0;
        }
    }

    // 抛出含 Windows 换行符的异常，验证按行输出时不会重复写入 \r。
    [Command("crlf-boom", Desc = "回车")]
    public sealed class CrlfBoom(CommandContext ctx) : Command(ctx)
    {
        [Action(Default = true)]
        public int Run()
        {
            throw new InvalidOperationException("line1\r\nline2");
        }
    }

    // 提供未标记为命令的中间基类，验证扫描能识别间接继承 Command 的类型。
    public abstract class CommandBase(CommandContext ctx) : Command(ctx)
    {
    }
}
