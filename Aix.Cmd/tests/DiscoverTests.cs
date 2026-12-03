using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Aix.Cmd.Runtime;
using Xunit;

namespace Aix.Cmd.Tests;

// Discover 的扫描面:Resolve 认单个类型,Scan 把一组类型收进收集表。素材是编译在测试 dll 里的夹具
//(CommandFixtures 合法的、BrokenCommandFixtures 违约的),两条路都走:运行时的真实 Type,
// 与 MetadataLoadContext 从文件读出来的 Type——exe 喂给 Discover 的是后者;两个世界的 Type 对象永不相等,
// 哪里按全名比就在这里验
public class DiscoverTests
{
    private static Assembly TestAsm => typeof(DiscoverTests).Assembly;

    private static string TestAsmName => TestAsm.GetName().Name!;

    private static string TestDir => Path.GetDirectoryName(TestAsm.Location)!;

    // 合法夹具全集(建树之前不分层级:根命令与各级子命令都在收集表里);CmdShapes 的基类 CommandBase 不是命令,不在表里
    private static readonly Type[] Valid =
    [
        typeof(CommandFixtures.CmdFull), typeof(CommandFixtures.CmdBare),
        typeof(CommandFixtures.CmdNoDefault), typeof(CommandFixtures.CmdWords),
        typeof(CommandFixtures.CmdTypes),
        typeof(CommandFixtures.Group), typeof(CommandFixtures.Group.LeafA),
        typeof(CommandFixtures.Group.LeafB), typeof(CommandFixtures.Group.LeafF),
        typeof(CommandFixtures.Parented),
        typeof(CommandFixtures.CmdOverload),
        typeof(CommandFixtures.Mixed), typeof(CommandFixtures.Mixed.Inner),
        typeof(CommandFixtures.Outer), typeof(CommandFixtures.Outer.Middle.LeafE),
        typeof(CommandFixtures.CmdSolo), typeof(CommandFixtures.CmdShapes),
        typeof(BrokenCommandFixtures.RootA), typeof(BrokenCommandFixtures.RootA.RootB)
    ];

    // 违约夹具与它该记下的那一条问题(全文):Resolve 抛的、Scan 记的、这里写的必须是同一句
    private static readonly (Type Type, string Problem)[] Contracts = BuildContracts();

    private static (Type Type, string Problem)[] BuildContracts()
    {
        var space = typeof(BrokenCommandFixtures.SpaceName);
        var conflict = typeof(BrokenCommandFixtures.RootA.Conflict);
        var rootA = typeof(BrokenCommandFixtures.RootA);
        var rootB = typeof(BrokenCommandFixtures.RootA.RootB);
        var abstractDemo = typeof(BrokenCommandFixtures.AbstractDemo);
        var generic = typeof(BrokenCommandFixtures.OpenGeneric<>);
        var nestedGeneric = typeof(BrokenCommandFixtures.GenericHolder<>.NestedGeneric);
        var orphan = typeof(BrokenCommandFixtures.NotCommand);
        var noCtor = typeof(BrokenCommandFixtures.WrongCtor);
        var genericAction = typeof(BrokenCommandFixtures.GenericAction);
        var voidAction = typeof(BrokenCommandFixtures.VoidAction);
        var dupActions = typeof(BrokenCommandFixtures.DupActions);
        var dupCase = typeof(BrokenCommandFixtures.DupCaseActions);
        var twoDefaults = typeof(BrokenCommandFixtures.TwoDefaults);
        var dupParams = typeof(BrokenCommandFixtures.DupParams);
        var uri = typeof(BrokenCommandFixtures.UriAction);
        var grid = typeof(BrokenCommandFixtures.GridAction);
        var jagged = typeof(BrokenCommandFixtures.JaggedAction);
        var empty = typeof(BrokenCommandFixtures.EmptyName);
        return
        [
            (space, $"command name 'has space' ({space.FullName}) must not contain whitespace"),
            (conflict,
                $"{conflict.FullName}: nested in '{rootA.FullName}' but Parent points to '{rootB.FullName}'"),
            (abstractDemo, $"command 'abstract-demo' ({abstractDemo.FullName}) is abstract and cannot run actions"),
            (generic, $"command 'generic-demo' ({generic.FullName}) is an open generic type and cannot run actions"),
            (nestedGeneric,
                $"command 'nested-generic-demo' ({nestedGeneric.FullName}) is an open generic type and cannot run actions"),
            (orphan, $"command 'orphan-demo' ({orphan.FullName}) does not inherit from Command"),
            (noCtor, $"command 'no-ctor-demo' ({noCtor.FullName}) must have a public constructor taking a Context"),
            (genericAction, $"{genericAction.FullName}.Run: action must be a non-generic method"),
            (voidAction, $"{voidAction.FullName}.Run: action must return int or Task<int>"),
            (dupActions, $"command 'dup-action-demo' ({dupActions.FullName}) has duplicate action 'Run' and 'Run'"),
            (dupCase, $"command 'dup-case-action-demo' ({dupCase.FullName}) has duplicate action 'RUN' and 'Run'"),
            (twoDefaults,
                $"command 'two-defaults-demo' ({twoDefaults.FullName}) has multiple default actions: Alpha, Beta"),
            (dupParams, $"{dupParams.FullName}.Run: duplicate parameter 'x' and 'X'"),
            (uri, $"{uri.FullName}.Run: parameter 'u' type System.Uri is not supported"),
            (grid, $"{grid.FullName}.Run: parameter 'grid' type System.Int32[,] is not supported"),
            (jagged, $"{jagged.FullName}.Run: parameter 'grid' type System.Int32[][] is not supported"),
            (empty, $"command name '' ({empty.FullName}) must not be empty")
        ];
    }

    // 解析池与 exe 扫描时同一个形状:部署目录里的全部 dll(测试进程里 = 测试输出目录)+ 运行时自带的全部 dll。
    // 同名文件只留先见到的(测试输出目录在前,与运行时找程序集的先后一致);without = 从池里拿掉的 dll,造"它没部署"的场景
    private static string[] Pool(string? without = null)
    {
        var files = new List<string>();
        foreach (var dir in new[] { TestDir, RuntimeEnvironment.GetRuntimeDirectory() })
            files.AddRange(Directory.GetFiles(dir, "*.dll"));

        var pool = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
            if (!string.Equals(Path.GetFileName(file), without, StringComparison.OrdinalIgnoreCase))
                pool.TryAdd(Path.GetFileName(file), file);
        return [.. pool.Values];
    }

    // 走 exe 扫描部署目录的同一条路:类型来自 MetadataLoadContext。返回的 CommandInfo 只装字符串,出得了这道门
    private static (Dictionary<string, CommandInfo> Commands, List<string> Problems) ScanMetadata(
        string? without = null)
    {
        using var mlc = new MetadataLoadContext(new PathAssemblyResolver(Pool(without)));
        return Scan(mlc.LoadFromAssemblyPath(TestAsm.Location).GetTypes());
    }

    private static (Dictionary<string, CommandInfo> Commands, List<string> Problems) Scan(IEnumerable<Type> types)
    {
        var commands = new Dictionary<string, CommandInfo>();
        var problems = new List<string>();
        Discover.Scan(types, commands, problems);
        return (commands, problems);
    }

    // 合法夹具在收集表里的那一条
    private static CommandInfo Find(Type type)
    {
        return ScanMetadata().Commands[type.FullName!];
    }

    // 合法夹具建好的根表(子命令住父节点的 Subs 里,不在根表里)
    private static Dictionary<string, CommandInfo> Roots()
    {
        return Discover.BuildTree(ScanMetadata().Commands);
    }

    // 整棵树摊平成行(根按名字序,子命令跟在父后面),每行 = 路径/类/程序集/描述/是否开放扩展/动作表:两份产出逐行比
    private static List<string> Dump(Dictionary<string, CommandInfo> roots)
    {
        var lines = new List<string>();
        foreach (var root in roots.Values.OrderBy(r => r.Name, StringComparer.Ordinal))
            DumpNode(root, lines);
        return lines;
    }

    private static void DumpNode(CommandInfo cmd, List<string> lines)
    {
        var actions = string.Join("; ", cmd.Actions.Select(a =>
            $"{a.Name}{(a.Default ? "*" : "")}({a.Desc})[" + string.Join(", ", a.Args.Select(p =>
                $"{p.Name}:{p.Type}{(p.Required ? "!" : "")}={p.Default}{(p.Repeatable ? "[]" : "")}")) + "]"));
        lines.Add($"{cmd.Path} | {cmd.Classname} | {cmd.AsmName} | {cmd.Desc} | extensible={cmd.Extensible} | {actions}");
        foreach (var sub in cmd.Subs) DumpNode(sub, lines);
    }

    // 沿父链找 Command(真实 Type,可以直接比)
    private static bool InheritsCommand(Type type)
    {
        for (var t = type.BaseType; t is not null; t = t.BaseType)
            if (t == typeof(Command)) return true;
        return false;
    }

    [Fact]
    public void 扫描_合法的全部进表_违约的各记一条问题()
    {
        var (commands, problems) = ScanMetadata();

        // 进表的恰好是合法夹具,键 = 类全名
        Assert.Equal(
            Valid.Select(t => t.FullName!).OrderBy(n => n, StringComparer.Ordinal),
            commands.Keys.OrderBy(n => n, StringComparer.Ordinal));
        // 每个违约夹具恰好一条,全文对得上:坏类不耽误别的类进表
        Assert.Equal(
            Contracts.Select(c => c.Problem).OrderBy(p => p, StringComparer.Ordinal),
            problems.OrderBy(p => p, StringComparer.Ordinal));
    }

    [Fact]
    public void 扫描_名字来自构造参数_描述来自命名参数()
    {
        var cmd = Find(typeof(CommandFixtures.CmdFull));
        Assert.Equal("start-demo", cmd.Name);
        Assert.Equal("演示命令", cmd.Desc);
        Assert.Equal(typeof(CommandFixtures.CmdFull).FullName, cmd.Classname);
        // 所在程序集记简单名,不记文件路径:同一条命令换个路径写法仍是同一条(见 命令身份_…)
        Assert.Equal(TestAsmName, cmd.AsmName);
    }

    [Fact]
    public void 扫描_动作来自方法_参数即选项()
    {
        var cmd = Find(typeof(CommandFixtures.CmdFull));
        // 动作名=C# 方法名,按名字排序;[Action(true)] 标记默认动作
        Assert.Equal(
            [("Boom", false), ("Kickoff", false), ("Run", true)],
            cmd.Actions.Select(a => (a.Name, a.Default)));

        var run = cmd.Actions.Single(a => a.Name == "Run");
        Assert.Equal("默认动作", run.Desc);
        // 参数即选项:名字/类型来自参数声明,描述来自 [Desc],没写补 "";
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
        var userid = Assert.Single(cmd.Actions.Single(a => a.Name == "Kickoff").Args);
        Assert.True(userid.Required);
        Assert.Equal("", userid.Default);
    }

    [Fact]
    public void 扫描_无参数动作得到空参数表()
    {
        var cmd = Find(typeof(CommandFixtures.CmdBare));
        Assert.Equal("", cmd.Desc);
        var action = Assert.Single(cmd.Actions);
        Assert.Empty(action.Args);
    }

    [Fact]
    public void 扫描_静态类不带动作可当分组容器()
    {
        // static class 在 IL 里就是抽象的:不带动作的节点永不实例化,不需要构造函数,照常登记
        var cmd = Find(typeof(CommandFixtures.Group));
        Assert.Equal(typeof(CommandFixtures.Group).FullName, cmd.Classname);
        Assert.Empty(cmd.Actions);
        // 嵌套的子命令各自是一条,父类型记的是容器
        Assert.Equal(typeof(CommandFixtures.Group).FullName,
            Find(typeof(CommandFixtures.Group.LeafA)).ParentType);
    }

    [Fact]
    public void 扫描_嵌套子命令挂到外层命令下()
    {
        var group = Roots()["group-demo"];
        // 子命令按名字排序;嵌套来的、Parent 来的、两条来路都给的混在同一棵子树里不分先后
        Assert.Equal(["leaf-a", "leaf-b", "leaf-f", "parented"], group.Subs.Select(s => s.Name));
        Assert.Equal(typeof(CommandFixtures.Group.LeafA).FullName, group.Subs[0].Classname);
        // 完整路径:根节点等于自己,子节点是"父路径 + 空格 + 自己"
        Assert.Equal("group-demo", group.Path);
        Assert.Equal("group-demo leaf-a", group.Subs[0].Path);
    }

    [Fact]
    public void 扫描_Parent把类挂到别处声明的树下()
    {
        // Parented 类不住在 Group 身体里(跨 dll 挂树的等价姿势),不该出现在根表
        var roots = Roots();
        Assert.DoesNotContain("parented", roots.Keys);
        var parented = roots["group-demo"].Subs.Single(s => s.Name == "parented");
        Assert.Equal(typeof(CommandFixtures.Parented).FullName, parented.Classname);
        Assert.Equal("group-demo parented", parented.Path);
    }

    [Fact]
    public void 扫描_容器自己的动作与嵌套子命令并存()
    {
        var cmd = Roots()["mixed-demo"];
        Assert.Equal(["Run"], cmd.Actions.Select(a => a.Name));
        Assert.Equal(["inner"], cmd.Subs.Select(s => s.Name));
        Assert.Equal("mixed-demo inner", cmd.Subs[0].Path);
    }

    [Fact]
    public void 扫描_同名重载只认带注解的方法()
    {
        // [Action] 只标在带参重载上:动作表只此一条,同名无参重载与静态同名方法都不是动作
        var cmd = Find(typeof(CommandFixtures.CmdOverload));
        var run = Assert.Single(cmd.Actions);
        Assert.Equal(("Run", true), (run.Name, run.Default));
        var arg = Assert.Single(run.Args);
        Assert.Equal(("x", "int", true), (arg.Name, arg.Type, arg.Required));
    }

    [Fact]
    public void 扫描_数组参数与标量同规进选项表()
    {
        // 数组与标量一样进 Args 当选项,值走重复键(--words=a --words=b);没给就是空数组,天然可选(Required 恒 false)
        var action = Assert.Single(Find(typeof(CommandFixtures.CmdWords)).Actions);
        Assert.Equal(
            [
                ("name", "名字", "string", true),
                ("words", "剩余词", "string[]", false)
            ],
            action.Args.Select(a => (a.Name, a.Desc, a.Type, a.Required)));
        // 只有数组标 repeatable(用法页给 optional, repeatable)
        Assert.Equal([false, true], action.Args.Select(a => a.Repeatable));
    }

    [Fact]
    public void 扫描_enum与long_double参数进信息表()
    {
        var args = Find(typeof(CommandFixtures.CmdTypes)).Actions.Single(a => a.Name == "Run").Args;
        // 枚举的 Type 一栏直接列合法值;默认值按名字回填(不吐底子类型的数字)
        var mode = args.Single(p => p.Name == "mode");
        Assert.Equal("Debug|Release", mode.Type);
        Assert.Equal("Release", mode.Default);
        Assert.Equal("long", args.Single(p => p.Name == "count").Type);
        Assert.Equal("double", args.Single(p => p.Name == "ratio").Type);
        // 数组的 Type 一栏是"元素展示名[]":值走重复键(--ids=1 --ids=2)
        Assert.Equal("int[]", args.Single(p => p.Name == "ids").Type);
    }

    [Fact]
    public void 扫描_Extensible读自注解_默认开放()
    {
        // 没写 = 默认开放;group-demo 写了 Extensible = false(同 dll 的 parented 照样挂得上)
        Assert.True(Find(typeof(CommandFixtures.CmdFull)).Extensible);
        Assert.False(Find(typeof(CommandFixtures.Group)).Extensible);
        Assert.Equal(["leaf-a", "leaf-b", "leaf-f", "parented"], Roots()["group-demo"].Subs.Select(s => s.Name));
    }

    [Fact]
    public void 扫描_嵌套在不带注解的普通类里_越过它找带注解的外层()
    {
        // 中间那层只是代码组织,不是命令:叶子挂到最外层的命令下,路径隔过它
        var outer = Roots()["outer-demo"];
        Assert.Equal(typeof(CommandFixtures.Outer).FullName, outer.Classname);
        var leaf = Assert.Single(outer.Subs);
        Assert.Equal(typeof(CommandFixtures.Outer.Middle.LeafE).FullName, leaf.Classname);
        Assert.Equal("outer-demo leaf-e", leaf.Path);
    }

    [Fact]
    public void 扫描_嵌套与Parent指向同一个类_不算打架()
    {
        // 两条来路都给、指向同一个类 = 一致;记下的父类型就是它,挂进树里与别的子命令一样
        Assert.Equal(typeof(CommandFixtures.Group).FullName, Find(typeof(CommandFixtures.Group.LeafF)).ParentType);
        Assert.Equal("group-demo leaf-f", Roots()["group-demo"].Subs.Single(s => s.Name == "leaf-f").Path);
    }

    [Fact]
    public void 扫描_隔了一跳的业务基类也算继承Command()
    {
        // CmdShapes 继承业务基类(它再继承 Command):沿父链找得到就是命令,不要求直接继承
        Assert.Equal(typeof(CommandFixtures.CmdShapes).FullName, Find(typeof(CommandFixtures.CmdShapes)).Classname);
    }

    [Fact]
    public void 扫描_参数形状面_bool默认true_flags组合_float_枚举数组_默认null()
    {
        var args = Find(typeof(CommandFixtures.CmdShapes)).Actions.Single().Args;
        Assert.Equal(["colors", "features", "flag", "note", "ratio"], args.Select(a => a.Name));

        // 枚举数组的 Type 一栏 = 元素合法值 + [];数组没有默认值一栏
        Assert.Equal(("Red|Blue[]", "", true), (args[0].Type, args[0].Default, args[0].Repeatable));
        // 枚举的合法值按底层值排(None=0, Fast=1, Safe=2,恰好也是声明顺序);flags 组合的默认值换不回名字,退回数字
        Assert.Equal(("None|Fast|Safe", false, "3"), (args[1].Type, args[1].Required, args[1].Default));
        Assert.Equal(("bool", false, "true"), (args[2].Type, args[2].Required, args[2].Default));
        // 默认值为 null:可选,默认值一栏空
        Assert.Equal(("string", false, ""), (args[3].Type, args[3].Required, args[3].Default));
        Assert.Equal(("float", false, "0.5"), (args[4].Type, args[4].Required, args[4].Default));
    }

    [Fact]
    public void 扫描_真实Type与metadata读出的结果一致()
    {
        // exe 自己 dll 里的命令走真实 Type,部署目录里的命令走 metadata:两条路读同一个 dll,产出必须一样,
        // 不然同一个命令在树里就是两套形状
        var (realCommands, realProblems) = Scan(TestAsm.GetTypes());
        var (metaCommands, metaProblems) = ScanMetadata();

        Assert.Equal(metaProblems.OrderBy(p => p, StringComparer.Ordinal),
            realProblems.OrderBy(p => p, StringComparer.Ordinal));
        Assert.Equal(metaCommands.Keys.OrderBy(k => k, StringComparer.Ordinal),
            realCommands.Keys.OrderBy(k => k, StringComparer.Ordinal));
        // CommandInfo 是引用语义(Equals 比的是身份三件,不比正文):两份产出摊平成行逐行比
        Assert.Equal(Dump(Discover.BuildTree(metaCommands)), Dump(Discover.BuildTree(realCommands)));
    }

    [Fact]
    public void 扫描_同一个类全名进了两次_记一条问题()
    {
        // 收集表跨程序集共用:一个类全名只能有一条,再出现只能来自另一个程序集(两份 dll 里写了同一个类)——
        // 记一条问题,留下的是先到的那条。素材只有这一份测试 dll,所以句子两头是同一个程序集名
        var first = ScanMetadata().Commands[typeof(CommandFixtures.CmdFull).FullName!];
        var commands = new Dictionary<string, CommandInfo> { [first.Classname] = first };
        var problems = new List<string>();

        Discover.Scan([typeof(CommandFixtures.CmdFull)], commands, problems);

        var problem = Assert.Single(problems);
        Assert.Equal(
            $"command class '{first.Classname}' is declared in both '{TestAsmName}' and '{TestAsmName}'",
            problem);
        Assert.Same(first, commands[first.Classname]);
    }

    [Fact]
    public void 扫描_依赖的程序集不在解析池里_问题带类型与所在程序集()
    {
        // 夹具都标 [Command],合法的那些还继承 Command(注解与基类都住在 Aix.Cmd.dll):解析池里没有它,这些类型的注解与基类就读不出来。
        // MetadataLoadContext 的 GetTypes 照样给得出它们,碰到才炸,异常消息里只有缺的那个程序集——
        // 问题行得带上是哪个类型、哪个 dll 里的,部署的人才知道缺的东西是谁在用
        var (commands, problems) = ScanMetadata(without: "Aix.Cmd.dll");
        Assert.Empty(commands);

        var lines = problems.Select(p => Regex.Match(p, @"^cannot read type '(.+)' of '(.+)': (.+)$")).ToList();
        Assert.All(lines, m => Assert.True(m.Success, $"not a 'cannot read type' line: {m.Value}"));

        // 每个碰得到 Aix.Cmd 的类型各一条:标了 [Command] 的(注解读不出来),或继承了 Command 的(基类解析不了,
        // 哪怕自己没标 [Command],如夹具里的业务基类);别的类型不碰 Aix.Cmd,一条不记
        var touching = TestAsm.GetTypes()
            .Where(t => t.IsDefined(typeof(CommandAttribute), false)
                        || InheritsCommand(t))
            .Select(t => t.FullName!)
            .OrderBy(n => n, StringComparer.Ordinal);
        Assert.Equal(touching, lines.Select(m => m.Groups[1].Value).OrderBy(n => n, StringComparer.Ordinal));
        Assert.All(lines, m => Assert.Equal(TestAsmName, m.Groups[2].Value));

        // 缺的就是 Aix.Cmd:行尾是 MetadataLoadContext 自己的那句
        var full = lines.Single(m => m.Groups[1].Value == typeof(CommandFixtures.CmdFull).FullName);
        Assert.Contains("Could not find assembly 'Aix.Cmd", full.Groups[3].Value);
    }

    [Fact]
    public void 命令身份_名字类名程序集相同即同一条()
    {
        // 命令身份 = 名字 + 类名 + 所在程序集,不比文件路径(信息里也不记路径):换个路径写法还是同一条;
        // 描述不是身份
        var a = new CommandInfo("demo", "Ns.A", "", []) { AsmName = "aix" };
        var b = new CommandInfo("demo", "Ns.A", "描述不同也不算", []) { AsmName = "aix" };
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());

        // 别的程序集里同名同类的是另一条(登记根命令时按重名报错,见 Context.AddCommands);名字、类名同理
        Assert.NotEqual(a, new CommandInfo("demo", "Ns.A", "", []) { AsmName = "other" });
        Assert.NotEqual(a, new CommandInfo("demo2", "Ns.A", "", []) { AsmName = "aix" });
        Assert.NotEqual(a, new CommandInfo("demo", "Ns.B", "", []) { AsmName = "aix" });
    }

    [Fact]
    public void 解析_违反契约的命令抛ContractException_句子与扫描记下的同一条()
    {
        // Resolve 自己抛的(aix.dll 里的命令走这条路,异常直接冒到入口收口);
        // Scan 只是接住同一个异常、把同一句话记进问题单子
        foreach (var (type, problem) in Contracts)
        {
            var e = Assert.Throws<ContractException>(() => Discover.Resolve(type));
            Assert.Equal(problem, e.Message);
        }
    }
}
