using System.Globalization;
using Aix.Alc;
using Aix.Cli.Commands;
using Aix.Cli.Core;
using Aix.Cli.Runtime;
using Xunit;

namespace Aix.Cli.Tests;

public class DiscoverTests : IDisposable
{
    // 扫描目标 = 测试工程输出目录;夹具命令类(见本文件底部)就编译在测试 dll 里,
    // 所以断言先用 Dll 过滤出"本 dll 里的命令",不受同目录其他 dll 影响
    private static string TestDir =>
        Path.GetDirectoryName(typeof(DiscoverTests).Assembly.Location)!;

#if DEBUG
    private const string Config = "debug";
#else
    private const string Config = "release";
#endif

    // 热侧样例产物: 不在测试工程的依赖清单里(文件不归 Default/TPA 一侧), 测试宿主里
    // 唯一的外来业务 dll——拷 exe 旁已有的 dll 进去, 出的命令与原件那份分不出来, 递归只有它能钉
    private static string HotDll =>
        Path.Combine(AppContext.BaseDirectory, "..", "..", "SampleHot", Config, "SampleHot.dll");

    // 名册是进程级状态: 登记前先清场, 每个测试各自独立。
    // 扫描范围照 Aix.Run: exe 旁目录(测试进程里=测试目录, 含夹具与内建命令) + 给定目录,
    // 先扫描登记名册, 再从扫描结果里发现命令
    private static Dictionary<string, CommandInfo> ScanDirs(params string[] dirs)
    {
        Assemblies.Clear();
        return Discover.Scan(Metadata.Scan([AppContext.BaseDirectory, .. dirs]).Metas);
    }

    // 发现侧逐文件的问题经 Logger 打到 stderr(不抛, 命令照常返回): 要断言"没有误报"就得截住它
    private static (Dictionary<string, CommandInfo> Commands, string Stderr) ScanDirsWithErrors(params string[] dirs)
    {
        var old = Console.Error;
        var stderr = new StringWriter();
        Console.SetError(stderr);
        try
        {
            return (ScanDirs(dirs), stderr.ToString());
        }
        finally
        {
            Console.SetError(old);
        }
    }

    // 每条测试结束清掉名册与现役表(xunit 每条测试新建一个实例, 跑完调 Dispose):
    // 不把本类登记的东西留给别的测试类, 比如临时目录里登记过又删掉的样例路径
    public void Dispose()
    {
        Assemblies.Clear();
    }

    // 全量节点 = 根命令 + 各级子命令(树摊平);子命令住父节点的 Subs 里,不在根表里
    private static List<CommandInfo> ScanMine()
    {
        var commands = ScanDirs(TestDir);
        return commands.Values
            .SelectMany(SelfAndSubs)
            .Where(c => string.Equals(c.Dll, typeof(DiscoverTests).Assembly.Location,
                StringComparison.OrdinalIgnoreCase))
            .ToList();
    }

    private static IEnumerable<CommandInfo> SelfAndSubs(CommandInfo cmd)
    {
        yield return cmd;
        foreach (var sub in cmd.Subs.SelectMany(SelfAndSubs)) yield return sub;
    }

    private static CommandInfo Find(string name)
    {
        return ScanMine().Single(c => c.Name == name);
    }

    [Fact]
    public void 扫描_本dll里的命令全部找到且不多不少()
    {
        var names = ScanMine().Select(c => c.Name).ToHashSet();
        Assert.Equal(
            [
                "bare", "ctor-boom", "group-demo", "inner", "leaf-a", "leaf-b", "mixed-demo",
                "no-default", "overload", "parented", "start-demo", "types-demo", "words-demo"
            ],
            names);
    }

    [Fact]
    public void 扫描_名字来自构造参数_描述来自命名参数()
    {
        var cmd = Find("start-demo");
        Assert.Equal("演示命令", cmd.Desc);
        Assert.Equal("Aix.Cli.Tests.DiscoverTests+CmdFull", cmd.Classname);
        Assert.Equal(typeof(DiscoverTests).Assembly.Location, cmd.Dll,
            true);
    }

    [Fact]
    public void 扫描_动作来自方法_参数即选项()
    {
        var cmd = Find("start-demo");
        // 动作名=C# 方法名,按名字排序;[Action(true)] 标记默认动作
        Assert.Equal(
            [("Boom", false), ("Kickoff", false), ("Run", true)],
            cmd.Actions.Select(a => (a.Name, a.Default)));

        var run = cmd.Actions.Single(a => a.Name == "Run");
        Assert.Equal("默认动作", run.Desc);
        // 参数即选项:名字/类型来自参数声明,描述来自 [Desc],没写由解码侧补 "";
        // Required=没有默认值,Default=默认值的字符串形式(bool 小写);
        // 参数在扫描侧按名字排序:声明序 node/port/debug,出来是 debug/node/port
        Assert.Equal(
            [
                ("debug", "", "bool", false, "false"),
                ("node", "节点名", "string", false, "game"),
                ("port", "", "int", false, "3600")
            ],
            run.Args.Select(a => (a.Name, a.Desc, a.Type, a.Required, a.Default)));

        // kickoff 的 userid 没有默认值:必填
        var kickoff = cmd.Actions.Single(a => a.Name == "Kickoff");
        var userid = Assert.Single(kickoff.Args);
        Assert.True(userid.Required);
        Assert.Equal("", userid.Default);
    }

    [Fact]
    public void 扫描_无参数动作得到空参数表()
    {
        var cmd = Find("bare");
        Assert.Equal("", cmd.Desc);
        var action = Assert.Single(cmd.Actions);
        Assert.Empty(action.Args);
    }

    [Fact]
    public void 扫描_静态类不带动作可当分组容器()
    {
        // static class 在 IL 里就是抽象的:不带动作的节点永不实例化,不需要构造函数,照常登记
        var cmd = Find("group-demo");
        Assert.Equal("Aix.Cli.Tests.DiscoverTests+Group", cmd.Classname);
        Assert.Empty(cmd.Actions);
    }

    [Fact]
    public void 扫描_嵌套子命令挂到外层命令下()
    {
        var group = Find("group-demo");
        // 子命令按名字排序;嵌套来的与 Parent 来的混在同一棵子树里不分先后
        Assert.Equal(["leaf-a", "leaf-b", "parented"], group.Subs.Select(s => s.Name));
        Assert.Equal("Aix.Cli.Tests.DiscoverTests+Group+LeafA", group.Subs[0].Classname);
        // 完整路径:根节点等于自己,子节点是"父路径 + 空格 + 自己"
        Assert.Equal("group-demo", group.Path);
        Assert.Equal("group-demo leaf-a", group.Subs[0].Path);
    }

    [Fact]
    public void 扫描_Parent把类挂到别处声明的树下()
    {
        // Parented 类不住在 Group 身体里(跨 dll 挂树的等价姿势),不该出现在根表
        var commands = ScanDirs(TestDir);
        Assert.DoesNotContain("parented", commands.Keys);
        var parented = Find("parented");
        Assert.Equal("Aix.Cli.Tests.DiscoverTests+Parented", parented.Classname);
        Assert.Equal("group-demo parented", parented.Path);
    }

    [Fact]
    public void 扫描_容器自己的动作与嵌套子命令并存()
    {
        var cmd = Find("mixed-demo");
        Assert.Equal(["Run"], cmd.Actions.Select(a => a.Name));
        Assert.Equal(["inner"], cmd.Subs.Select(s => s.Name));
        Assert.Equal("mixed-demo inner", cmd.Subs[0].Path);
    }

    [Fact]
    public void 扫描_同名重载只认带注解的方法()
    {
        // [Action] 只标在带参重载上:动作表只此一条,同名无参重载与静态同名方法都不是动作;
        // 执行侧按同一口径挑方法(见 AixTests 运行_同名重载绑定带注解的方法)
        var cmd = Find("overload");
        var run = Assert.Single(cmd.Actions);
        Assert.Equal(("Run", true), (run.Name, run.Default));
        var arg = Assert.Single(run.Args);
        Assert.Equal(("x", "int", true), (arg.Name, arg.Type, arg.Required));
    }

    [Fact]
    public void 扫描_数组参数与标量同规进选项表()
    {
        // 数组参数不再有特殊通道:与标量一样进 Args 当选项,值走重复键(--words=a --words=b);
        // 没给就是空数组,天然可选(Required 恒 false)
        var cmd = Find("words-demo");
        var action = Assert.Single(cmd.Actions);
        Assert.Equal(
            [
                ("name", "名字", "string", true),
                ("words", "剩余词", "string[]", false)
            ],
            action.Args.Select(a => (a.Name, a.Desc, a.Type, a.Required)));
    }

    [Fact]
    public void 扫描_空目录不报错_没有来自该目录的命令()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aix-empty-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // 空目录: 业务侧没有命令; exe 旁的(测试进程里=测试目录,含夹具与内建)照常都在
            var commands = ScanDirs(dir);
            Assert.Contains(commands.Values, c => c.Classname == "Aix.Cli.Commands.Help");
            Assert.DoesNotContain(commands.Values, c =>
                c.Dll.StartsWith(dir, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Directory.Delete(dir);
        }
    }

    [Fact]
    public void 扫描_内建命令来自exe旁目录()
    {
        var commands = ScanDirs(TestDir);
        Assert.Contains(commands.Values, c => c.Classname == "Aix.Cli.Commands.Help");
        Assert.Contains(commands.Values, c => c.Classname == "Aix.Cli.Commands.Version");

        // Help 的动作只有一个 string[] 参数:'aix help server' 的路径词由 Help 构造时转成重复的
        // --commands 选项(直接敲 --commands=server 也一样);没给 = 空数组 = 根清单
        var help = commands.Values.Single(c => c.Classname == "Aix.Cli.Commands.Help");
        var action = Assert.Single(help.Actions);
        var arg = Assert.Single(action.Args);
        Assert.Equal(("commands", "command names", "string[]", false),
            (arg.Name, arg.Desc, arg.Type, arg.Required));
    }

    [Fact]
    public void 扫描_子目录里的dll递归找到()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aix-sub-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "apps"));
        try
        {
            // 部署目录按 libs/apps 分子目录放 dll: 扫描登记(Metadata.Scan)递归列文件, 不是只看根这一层。
            // 夹具用外来的 SampleHot: 拷 exe 旁已有的 dll, 出的命令与原件那份分不出来, 钉不出递归
            File.Copy(HotDll, Path.Combine(dir, "apps", "SampleHot.dll"), true);
            var commands = ScanDirs(dir);

            var hot = commands.Values.Single(c => c.Name == "hot-demo");
            Assert.StartsWith(dir, hot.Dll, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void 扫描_同名dll两份拷贝时扫描不崩()
    {
        // 部署时 libs 里会躺着一份 aix.dll(构建输出拷引用), exe 旁还有一份:
        // 两份内容相同算同一份, 扫描不崩, 出的命令不重复, 也不把副本报成重名。
        // 副本放临时目录不放测试输出目录: 进程中途被杀时留下的副本, 会让之后每次扫描 exe 旁目录都多扫到一份
        var dir = Path.Combine(Path.GetTempPath(), "aix-dup-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(dir, "libs"));
        try
        {
            File.Copy(Path.Combine(TestDir, "aix.dll"), Path.Combine(dir, "libs", "aix.dll"));
            var (commands, stderr) = ScanDirsWithErrors(dir);
            Assert.Contains(commands.Values, c => c.Name == "start-demo");
            Assert.Single(commands.Values, c => c.Classname == "Aix.Cli.Commands.Help");
            Assert.DoesNotContain("command scan failed", stderr);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void 扫描_同一程序集两份拷贝不误报重名()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aix-copy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // exe 旁与部署目录各放着一份 aix.dll(同名同类): 内容相同算同一份,
            // 出的命令不多不少——Help 仍只有一条, 副本也不报重名
            File.Copy(Path.Combine(TestDir, "aix.dll"), Path.Combine(dir, "aix.dll"));
            var (commands, stderr) = ScanDirsWithErrors(TestDir, dir);
            Assert.Single(commands.Values, c => c.Classname == "Aix.Cli.Commands.Help");
            Assert.DoesNotContain("command scan failed", stderr);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void 扫描_坏文件逐个跳过_同目录好dll照常出命令()
    {
        var dir = Path.Combine(Path.GetTempPath(), "aix-baddll-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            // 连合法 PE 都不是(拷一半/文本改名): 登记侧只跳过它自己, 不炸扫描;
            // 命令发现同样逐文件跳过, 同目录的好业务 dll 照常出命令(原生库静默跳过, 不算问题)。
            // 扫描降级还没做(待定): 现在 Metadata.Scan 遇到坏文件整体抛错, 这条先红着;
            // 跳过的问题文字从哪出(返回给调用方还是打到 stderr)跟降级一起定, 定了再补"问题带文件名"的断言
            File.WriteAllText(Path.Combine(dir, "bad.dll"), "not a managed dll");
            File.Copy(HotDll, Path.Combine(dir, "SampleHot.dll"), true);

            var commands = ScanDirs(dir);
            Assert.Contains(commands.Values, c => c.Classname == "Aix.Cli.Commands.Help");
            var hot = commands.Values.Single(c => c.Name == "hot-demo");
            Assert.StartsWith(dir, hot.Dll, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void 扫描_enum与long_double参数进信息表()
    {
        var cmd = ScanMine().First(c => c.Name == "types-demo");
        var args = cmd.Actions.Single(a => a.Name == "Run").Args;
        // 枚举的 Type 一栏直接列合法值;默认值按名字回填(不吐底子类型的数字)
        var mode = args.Single(p => p.Name == "mode");
        Assert.Equal("Debug|Release", mode.Type);
        Assert.Equal("Release", mode.Default);
        Assert.Equal("long", args.Single(p => p.Name == "count").Type);
        Assert.Equal("double", args.Single(p => p.Name == "ratio").Type);
        // 数组的 Type 一栏是"元素展示名[]":值走重复键(--ids=1 --ids=2)
        Assert.Equal("int[]", args.Single(p => p.Name == "ids").Type);
    }

    // ---------- 建树错误:拿手搓的节点直接喂 BuildTree(这些错没法用夹具造,会废掉整个扫描) ----------

    private static CommandInfo Node(string name, string typeName, string? parent = null,
        params ActionInfo[] actions)
    {
        return new CommandInfo(name, typeName, "test.dll", "", [.. actions])
            { ParentType = parent };
    }

    [Fact]
    public void 建树_根命令同名不同类报错()
    {
        var nodes = new Dictionary<string, CommandInfo>
        {
            ["Ns.A"] = Node("demo", "Ns.A", null, new ActionInfo("Run", "", [])),
            ["Ns.B"] = Node("demo", "Ns.B", null, new ActionInfo("Run", "", []))
        };
        var e = Assert.Throws<Exception>(() => Discover.BuildTree(nodes));
        Assert.Contains("duplicate command 'demo'", e.Message);
    }

    [Fact]
    public void 建树_父类型不在扫描结果里报孤儿()
    {
        var nodes = new Dictionary<string, CommandInfo>
        {
            ["Ns.A"] = Node("demo", "Ns.A", "Ns.Missing")
        };
        var e = Assert.Throws<Exception>(() => Discover.BuildTree(nodes));
        Assert.Contains("'Ns.Missing' is not a scanned command", e.Message);
    }

    [Fact]
    public void 建树_父链成环报错()
    {
        var nodes = new Dictionary<string, CommandInfo>
        {
            ["Ns.A"] = Node("a", "Ns.A", "Ns.B", new ActionInfo("Run", "", [])),
            ["Ns.B"] = Node("b", "Ns.B", "Ns.A", new ActionInfo("Run", "", []))
        };
        var e = Assert.Throws<Exception>(() => Discover.BuildTree(nodes));
        Assert.Contains("cycle", e.Message);
    }

    [Fact]
    public void 建树_兄弟子命令重名报错()
    {
        var nodes = new Dictionary<string, CommandInfo>
        {
            ["Ns.Group"] = Node("demo", "Ns.Group"),
            ["Ns.A"] = Node("x", "Ns.A", "Ns.Group"),
            ["Ns.B"] = Node("x", "Ns.B", "Ns.Group")
        };
        var e = Assert.Throws<Exception>(() => Discover.BuildTree(nodes));
        Assert.Contains("duplicate sub command 'x'", e.Message);
    }

    [Fact]
    public void 建树_根命令仅大小写不同报重名()
    {
        // 名字匹配全库忽略大小写,仅大小写不同的两条根命令没有共存余地
        var nodes = new Dictionary<string, CommandInfo>
        {
            ["Ns.A"] = Node("demo", "Ns.A", null, new ActionInfo("Run", "", [])),
            ["Ns.B"] = Node("Demo", "Ns.B", null, new ActionInfo("Run", "", []))
        };
        var e = Assert.Throws<Exception>(() => Discover.BuildTree(nodes));
        Assert.Contains("duplicate command 'Demo'", e.Message);
    }

    [Fact]
    public void 建树_兄弟子命令仅大小写不同报重名()
    {
        var nodes = new Dictionary<string, CommandInfo>
        {
            ["Ns.Group"] = Node("demo", "Ns.Group"),
            ["Ns.A"] = Node("case-a", "Ns.A", "Ns.Group"),
            ["Ns.B"] = Node("CASE-A", "Ns.B", "Ns.Group")
        };
        var e = Assert.Throws<Exception>(() => Discover.BuildTree(nodes));
        Assert.Contains("duplicate sub command 'CASE-A'", e.Message);
    }

    [Fact]
    public void 建树_子命令名撞父命令动作名报错()
    {
        var nodes = new Dictionary<string, CommandInfo>
        {
            ["Ns.Group"] = Node("demo", "Ns.Group", null, new ActionInfo("sys", "", [])),
            ["Ns.Sys"] = Node("sys", "Ns.Sys", "Ns.Group")
        };
        var e = Assert.Throws<Exception>(() => Discover.BuildTree(nodes));
        Assert.Contains("conflicts with action 'sys'", e.Message);
    }

    [Fact]
    public void 建树_既无动作又无子命令的空节点报错()
    {
        var nodes = new Dictionary<string, CommandInfo> { ["Ns.A"] = Node("demo", "Ns.A") };
        var e = Assert.Throws<Exception>(() => Discover.BuildTree(nodes));
        Assert.Contains("has no [Action] method and no sub command", e.Message);
    }

    // ParentAsm 程序集里的 parent 节点(按 extensible 开放或关闭扩展) + 挂在它下面、来自 childAsm 程序集的 child 节点
    private static Dictionary<string, CommandInfo> Attach(bool extensible, string childAsm)
    {
        return new Dictionary<string, CommandInfo>
        {
            ["Ns.Parent"] =
                new("parent", "Ns.Parent", "parent.dll", "", [new ActionInfo("Run", "", [])])
                    { AsmName = "ParentAsm", Extensible = extensible },
            ["Ns.Child"] =
                new("child", "Ns.Child", "child.dll", "", [new ActionInfo("Run", "", [])])
                    { ParentType = "Ns.Parent", AsmName = childAsm }
        };
    }

    [Fact]
    public void 建树_别的程序集往关了扩展的命令下挂子命令报错()
    {
        // 父命令写了 Extensible = false(如内建的 help/version):别的程序集用 Parent 挂到它下面,扫描期就报,不悄悄丢掉
        var e = Assert.Throws<Exception>(() => Discover.BuildTree(Attach(false, "ChildAsm")));
        Assert.Contains("cannot be attached under 'parent'", e.Message);
    }

    [Fact]
    public void 建树_别的程序集往开放扩展的命令下挂子命令照常()
    {
        var roots = Discover.BuildTree(Attach(true, "ChildAsm"));
        Assert.Equal(["child"], roots["parent"].Subs.Select(s => s.Name));
    }

    [Fact]
    public void 建树_同一程序集往关了扩展的命令下挂子命令照常()
    {
        // Extensible 只管别的程序集:同一个程序集里的嵌套/Parent 不受限
        var roots = Discover.BuildTree(Attach(false, "ParentAsm"));
        Assert.Equal(["child"], roots["parent"].Subs.Select(s => s.Name));
    }

    [Fact]
    public void 扫描_Extensible读自注解_默认开放_内建命令关了()
    {
        // 没写 = 默认开放;夹具 group-demo 写了 Extensible = false(同 dll 的 parented 照样挂得上)
        Assert.True(Find("start-demo").Extensible);
        Assert.False(Find("group-demo").Extensible);
        Assert.Equal(["leaf-a", "leaf-b", "parented"], Find("group-demo").Subs.Select(s => s.Name));

        // aix 自己的命令(help/version)都得关扩展:Context.AddCommands 留的是 SelfLoad 那份,开放了的话
        // 别的 dll 挂上来的子命令会被悄悄丢掉(见那里的注释);以后新增内建命令忘了写 Extensible = false,这里就红
        var builtin = typeof(Discover).Assembly.GetName().Name;
        var commands = ScanDirs(TestDir).Values.SelectMany(SelfAndSubs).Where(c => c.AsmName == builtin).ToList();
        Assert.Contains(commands, c => c.Name == "help");
        Assert.Contains(commands, c => c.Name == "version");
        Assert.All(commands, c => Assert.False(c.Extensible));
    }

    [Fact]
    public void 命令身份_同一程序集换个路径写法仍是同一条()
    {
        // 命令身份 = 名字 + 类名 + 所在程序集,不比文件路径:短路径、大小写不同、放了副本都还是同一条
        var a = new CommandInfo("demo", "Ns.A", @"C:\aix\aix.dll", "", []) { AsmName = "aix" };
        var b = new CommandInfo("demo", "Ns.A", @"C:\AIX~1\AIX.DLL", "", []) { AsmName = "aix" };
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());

        // 别的程序集里同名同类的是另一条(收集侧按撞名报错)
        var other = new CommandInfo("demo", "Ns.A", @"C:\aix\other.dll", "", []) { AsmName = "other" };
        Assert.NotEqual(a, other);
    }

    // ---------- 同名动作/同名参数:错误夹具不带 [Command](整份扫描看不见它),直接喂解析器 ----------

    [Fact]
    public void 解析_同名动作的重载报错()
    {
        // 动作名是命令行敲的词,命令行分不出重载;两个拼写都报出来(重载时两边同名)
        var e = Assert.Throws<Exception>(() => Actions.Resolve(typeof(DupActions), "dup"));
        Assert.Contains("duplicate action 'Run' and 'Run'", e.Message);
    }

    [Fact]
    public void 解析_仅大小写不同的动作名报错()
    {
        // Run 与 RUN 在忽略大小写的命令行里是同一个词;消息里两个拼写都有
        var e = Assert.Throws<Exception>(() => Actions.Resolve(typeof(DupCaseActions), "dup"));
        Assert.Contains("duplicate action", e.Message);
        Assert.Contains("RUN", e.Message);
    }

    [Fact]
    public void 解析_仅大小写不同的参数名报错()
    {
        // 参数名是 --key,选项袋大小写不敏感,x 与 X 会抢同一个键
        var m = typeof(DupParams).GetMethod("Run")!;
        var e = Assert.Throws<Exception>(() => Params.Resolve(typeof(DupParams), m));
        Assert.Contains("duplicate parameter 'x' and 'X'", e.Message);
    }

    [Fact]
    public void 解析_泛型动作方法报错()
    {
        // 泛型方法执行侧定不了泛型参数,Invoke 直接炸;与开放泛型参数一样按扫描错拦
        var e = Assert.Throws<Exception>(() => Actions.Resolve(typeof(GenericActions), "generic"));
        Assert.Contains("must be a non-generic method", e.Message);
    }

    // ---------- 夹具:只活在本测试 dll 里的样例命令(扫描+执行两用,须 public 可构造) ----------

    [Command("start-demo", Desc = "演示命令")]
    public sealed class CmdFull(Context ctx) : Command(ctx)
    {
        [Action(true, Desc = "默认动作")]
        public int Run([Desc("节点名")] string node = "game", int port = 3600, bool debug = false)
        {
            WriteLine($"run node={node} port={port} debug={debug}");
            return 0;
        }

        [Action(false, Desc = "踢人下线")]
        public Task<int> Kickoff(int userid)
        {
            WriteLine($"kickoff {userid}");
            return Task.FromResult(0);
        }

        // 演示运行错:动作执行中抛异常,由 Aix.Run 兜底收口
        [Action(false)]
        public int Boom()
        {
            throw new InvalidOperationException("boom");
        }
    }

    [Command("bare")]
    public sealed class CmdBare(Context ctx) : Command(ctx)
    {
        [Action(true)]
        public int Run()
        {
            return 0;
        }
    }

    // 两个动作都没标默认:裸调用会报"缺动作词"并附用法页(AixTests 那边的用法错场景)
    [Command("no-default", Desc = "无默认动作")]
    public sealed class CmdNoDefault(Context ctx) : Command(ctx)
    {
        [Action(false, Desc = "动作甲")]
        public int Alpha()
        {
            return 0;
        }

        [Action(false, Desc = "动作乙")]
        public int Beta()
        {
            return 0;
        }
    }

    // string[] 数组选项夹具:值走重复键 --words=a --words=b(扫描+AixTests 执行两用)
    [Command("words-demo")]
    public sealed class CmdWords(Context ctx) : Command(ctx)
    {
        [Action(true, Desc = "回声")]
        public int Echo([Desc("名字")] string name, [Desc("剩余词")] params string[] words)
        {
            WriteLine($"echo name={name} words={string.Join(",", words)}");
            return 0;
        }
    }

    // 类型面夹具:enum/long/double 三种参数(扫描+AixTests 执行两用);
    // ratio 用不变文化打印,断言不被机器区域带偏
    [Command("types-demo")]
    public sealed class CmdTypes(Context ctx) : Command(ctx)
    {
        public enum Mode
        {
            Debug,
            Release
        }

        [Action(true, Desc = "类型演示")]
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
        public sealed class LeafA(Context ctx) : Command(ctx)
        {
            [Action(true, Desc = "跑")]
            public int Run()
            {
                WriteLine("leaf-a run");
                return 0;
            }
        }

        [Command("leaf-b")]
        public sealed class LeafB(Context ctx) : Command(ctx)
        {
            [Action(true)]
            public int Run()
            {
                WriteLine("leaf-b run");
                return 0;
            }
        }
    }

    // 不住在 Group 身体里,靠 Parent 挂进它的树(跨 dll 挂树在同一个测试 dll 里的等价姿势)
    [Command("parented", Desc = "挂靠", Parent = typeof(Group))]
    public sealed class Parented(Context ctx) : Command(ctx)
    {
        [Action(true)]
        public int Run()
        {
            WriteLine("parented run");
            return 0;
        }
    }

    // 构造函数抛异常夹具:Runner 造实例走反射,异常会被裹进 TargetInvocationException,
    // 须拆开还原成业务自己的异常(与动作里的异常同一处理)(执行侧专用,扫描不碰构造)
    [Command("ctor-boom")]
    public sealed class CmdCtorBoom : Command
    {
        public CmdCtorBoom(Context ctx) : base(ctx)
        {
            throw new InvalidOperationException("ctor boom");
        }

        [Action(true)]
        public int Run()
        {
            return 0;
        }
    }

    // 同名重载夹具:[Action] 只标在带参重载上——同名无参重载与静态同名方法都不是动作,
    // 扫描侧忽略它们,执行侧也按注解挑方法(扫描+执行两用)
    [Command("overload")]
    public sealed class CmdOverload(Context ctx) : Command(ctx)
    {
        public int Run()
        {
            WriteLine("plain run");
            return 0;
        }

        public static int Run(string helper)
        {
            return 0;
        }

        [Action(true, Desc = "带参重载才是动作")]
        public int Run(int x)
        {
            WriteLine($"run x={x}");
            return 0;
        }
    }

    // 普通容器:自己的动作与嵌套子命令并存(裸敲走默认动作,给了子命令名就下钻)
    [Command("mixed-demo", Desc = "混合")]
    public sealed class Mixed(Context ctx) : Command(ctx)
    {
        [Action(true, Desc = "容器自己的动作")]
        public int Run()
        {
            WriteLine("mixed run");
            return 0;
        }

        [Command("inner", Desc = "内层")]
        public sealed class Inner(Context ctx) : Command(ctx)
        {
            [Action(true)]
            public int Run()
            {
                WriteLine("inner run");
                return 0;
            }
        }
    }

    // ---------- 错误夹具:不带 [Command],扫描看不见,只喂给解析器(不然扫描测试全被毒死) ----------

    public sealed class DupActions
    {
        [Action(true)]
        public int Run()
        {
            return 0;
        }

        [Action(false)]
        public int Run(int x)
        {
            return 0;
        }
    }

    public sealed class DupCaseActions
    {
        [Action(true)]
        public int Run()
        {
            return 0;
        }

        [Action(false)]
        public int RUN()
        {
            return 0;
        }
    }

    public sealed class DupParams
    {
        public int Run(int x, int X)
        {
            return 0;
        }
    }

    public sealed class GenericActions
    {
        [Action(true)]
        public int Run<T>(int x)
        {
            return 0;
        }
    }
}
