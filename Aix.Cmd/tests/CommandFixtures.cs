using Aix.Cmd;

namespace Aix.Cmd.Tests;

// 合法命令夹具:只活在测试 dll 里,给发现测试当素材。只被读元数据(Resolve/Scan),不实例化不执行,方法体都是摆设;
// 每个类是一种要在测试里认出来的形状,测试按类全名在收集表里找它。
// 形状:单默认动作(bare)/多动作+默认动作+参数(start-demo)/没有默认动作/数组参数/枚举与 long、double 参数/
// 静态容器与嵌套子命令/Parent 挂靠/越过普通类找外层/单个非默认动作/参数形状面(隔一跳的基类)/同名重载/动作与嵌套子命令并存
public static class CommandFixtures
{
    [Command("start-demo", Desc = "演示命令")]
    public sealed class CmdFull(Context ctx) : Command(ctx)
    {
        // 参数声明序 node/port/debug 故意与名字序不同:扫描侧按名字排序,出来是 debug/node/port
        [Action(true, Desc = "默认动作")]
        public int Run([Desc("节点名")] string node = "game", int port = 3600, bool debug = false) => 0;

        [Action(false, Desc = "踢人下线")]
        public Task<int> Kickoff(int userid) => Task.FromResult(0);

        [Action(false)]
        public int Boom() => 0;
    }

    [Command("bare")]
    public sealed class CmdBare(Context ctx) : Command(ctx)
    {
        [Action(true)]
        public int Run() => 0;
    }

    // 两个动作都没标默认:动作表两条,没有带星的
    [Command("no-default", Desc = "无默认动作")]
    public sealed class CmdNoDefault(Context ctx) : Command(ctx)
    {
        [Action(false, Desc = "动作甲")]
        public int Alpha() => 0;

        [Action(false, Desc = "动作乙")]
        public int Beta() => 0;
    }

    // 数组参数:与标量同规进选项表,值走重复键;params 在元数据里就是 string[]
    [Command("words-demo")]
    public sealed class CmdWords(Context ctx) : Command(ctx)
    {
        [Action(true, Desc = "回声")]
        public int Echo([Desc("名字")] string name, [Desc("剩余词")] params string[] words) => 0;
    }

    // 类型面:枚举/long/double/int[]。ids 故意不带默认值:数组天然可选(没给 = 空数组)
    [Command("types-demo")]
    public sealed class CmdTypes(Context ctx) : Command(ctx)
    {
        public enum Mode
        {
            Debug,
            Release
        }

        [Action(true, Desc = "类型演示")]
        public int Run(int[] ids, Mode mode = Mode.Release, long count = 2, double ratio = 0.5) => 0;
    }

    // 静态容器:纯分组节点,不带动作、永不实例化、没有构造函数。关了扩展(Extensible = false):
    // 只拦别的 dll 往它下面直接挂,同 dll 的 Parented 照样挂得上;不往下继承,leaf-a/leaf-b 仍是开放的
    [Command("group-demo", Desc = "分组", Extensible = false)]
    public static class Group
    {
        [Command("leaf-a", Desc = "叶子甲")]
        public sealed class LeafA(Context ctx) : Command(ctx)
        {
            [Action(true, Desc = "跑")]
            public int Run() => 0;
        }

        [Command("leaf-b")]
        public sealed class LeafB(Context ctx) : Command(ctx)
        {
            [Action(true)]
            public int Run() => 0;
        }

        // 嵌套与 Parent 同时给、指的是同一个类:两个事实源一致,不算打架
        [Command("leaf-f", Desc = "叶子己", Parent = typeof(Group))]
        public sealed class LeafF(Context ctx) : Command(ctx)
        {
            [Action(true)]
            public int Run() => 0;
        }
    }

    // 不住在 Group 身体里,靠 Parent 挂进它的树(跨 dll 挂树在同一个测试 dll 里的等价姿势)
    [Command("parented", Desc = "挂靠", Parent = typeof(Group))]
    public sealed class Parented(Context ctx) : Command(ctx)
    {
        [Action(true)]
        public int Run() => 0;
    }

    // 同名重载:[Action] 只标在带参重载上——同名无参重载与静态同名方法都不是动作
    [Command("overload")]
    public sealed class CmdOverload(Context ctx) : Command(ctx)
    {
        public int Run() => 0;

        public static int Run(string helper) => 0;

        [Action(true, Desc = "带参重载才是动作")]
        public int Run(int x) => 0;
    }

    // 普通容器:自己的动作与嵌套子命令并存
    [Command("mixed-demo", Desc = "混合")]
    public sealed class Mixed(Context ctx) : Command(ctx)
    {
        [Action(true, Desc = "容器自己的动作")]
        public int Run() => 0;

        [Command("inner", Desc = "内层")]
        public sealed class Inner(Context ctx) : Command(ctx)
        {
            [Action(true)]
            public int Run() => 0;
        }
    }

    // 中间夹一层不带 [Command] 的普通类:只是代码组织,不算父子——叶子越过它挂到最外层的命令下
    [Command("outer-demo", Desc = "外层")]
    public static class Outer
    {
        public static class Middle
        {
            [Command("leaf-e", Desc = "叶子戊")]
            public sealed class LeafE(Context ctx) : Command(ctx)
            {
                [Action(true)]
                public int Run() => 0;
            }
        }
    }

    // 只有一个动作、又不是默认动作:动作词必须敲(与 bare 正相反)
    [Command("solo-demo", Desc = "单动作")]
    public sealed class CmdSolo(Context ctx) : Command(ctx)
    {
        [Action(false, Desc = "唯一动作")]
        public int Run(int x) => 0;
    }

    // 参数形状面:bool 默认 true、flags 组合默认值(换不回名字)、float、枚举数组、默认值为 null;
    // 继承走业务基类(隔一跳也是命令)
    [Command("shape-demo", Desc = "形状")]
    public sealed class CmdShapes(Context ctx) : CommandBase(ctx)
    {
        [Flags]
        public enum Features
        {
            None = 0,
            Fast = 1,
            Safe = 2
        }

        public enum Color
        {
            Red,
            Blue
        }

        [Action(true)]
        public int Run(bool flag = true, Features features = Features.Fast | Features.Safe, float ratio = 0.5f,
            Color[] colors = null!, string? note = null) => 0;
    }

    // 业务基类:自己不是命令(没标 [Command]),命令继承它,它再继承 Command
    public abstract class CommandBase(Context ctx) : Command(ctx) { }
}
