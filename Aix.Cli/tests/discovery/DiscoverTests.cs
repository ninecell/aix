using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Aix.Cli.Runtime;
using Aix.Cmd;
using Aix.Cmd.Runtime;
using Xunit;

namespace Aix.Cli.Tests;

// 合法夹具与执行测试共用，违约夹具只存在独立的 SampleBroken.dll；两者都分别走 metadata 与真实 Type。
public class DiscoverTests
{
    private static Assembly TestAsm => typeof(DiscoverTests).Assembly;

    private static string TestAsmName => TestAsm.GetName().Name!;

    private static string TestDir => Path.GetDirectoryName(TestAsm.Location)!;

    // 全部合法夹具（包括非 public 的命令）；非命令业务基类和不带注解的中间容器不应进表。
    private static readonly Type[] Valid =
    [
        typeof(Fixtures.CmdFull), typeof(Fixtures.CmdBare), typeof(Fixtures.CmdNoDefault),
        typeof(Fixtures.CmdWords), typeof(Fixtures.CmdTypes), typeof(Fixtures.CmdSolo),
        typeof(Fixtures.Group), typeof(Fixtures.Group.LeafA), typeof(Fixtures.Group.LeafB),
        typeof(Fixtures.Parented), typeof(Fixtures.CmdCtorBoom), typeof(Fixtures.CmdOverload),
        typeof(Fixtures.Mixed), typeof(Fixtures.Mixed.Inner), typeof(Fixtures.CmdExit),
        typeof(Fixtures.Gate), typeof(Fixtures.Gate.LeafC), typeof(Fixtures.Deep),
        typeof(Fixtures.Deep.Mid), typeof(Fixtures.Deep.Mid.LeafD), typeof(Fixtures.Svc),
        typeof(Fixtures.Svc.Middle.Start), typeof(Fixtures.Nulls), typeof(Fixtures.CmdShape),
        typeof(Fixtures.CrlfBoom), typeof(Fixtures.CmdCaseOverload)
    ];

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

    // 走 exe 扫描部署目录的同一条路:类型来自 MetadataLoadContext。返回的声明不持有类型对象,出得了这道门
    private static (Dictionary<string, CommandDeclaration> Commands, List<string> Problems) ScanMetadata(
        string? path = null)
    {
        using var mlc = new MetadataLoadContext(new PathAssemblyResolver(Pool()));
        return Scan(mlc.LoadFromAssemblyPath(path ?? TestAsm.Location).GetTypes());
    }

    private static (Dictionary<string, CommandDeclaration> Commands, List<string> Problems) Scan(
        IEnumerable<Type> types)
    {
        var commands = new Dictionary<string, CommandDeclaration>();
        var problems = new List<string>();
        Discover.Scan(types, commands, problems);
        return (commands, problems);
    }

    // 合法夹具在收集表里的那一条
    private static CommandDeclaration Find(Type type)
    {
        return ScanMetadata().Commands[type.FullName!];
    }

    // 合法夹具建好的根表(子命令住父节点的 Children 里,不在根表里)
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
        lines.Add(
            $"{cmd.Path} | {cmd.Classname} | {cmd.AsmName} | {cmd.Desc} | extensible={cmd.Extensible} | {actions}");
        foreach (var sub in cmd.Children) DumpNode(sub, lines);
    }

    // 沿父链找 Command(真实 Type,可以直接比)
    private static bool InheritsCommand(Type type)
    {
        for (var t = type.BaseType; t is not null; t = t.BaseType)
            if (t == typeof(Command))
                return true;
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
        Assert.Empty(problems);

        var broken = ScanMetadata(BrokenSample.DllPath);
        Assert.Equal(["SampleBroken.RootA", "SampleBroken.RootA+RootB"],
            broken.Commands.Keys.Order(StringComparer.Ordinal));
        // 每个违约夹具恰好一条,全文对得上:坏类不耽误别的类进表
        Assert.Equal(
            BrokenSample.Contracts.Values.Order(StringComparer.Ordinal),
            broken.Problems.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void 扫描_名字来自构造参数_描述来自命名参数()
    {
        var cmd = Find(typeof(Fixtures.CmdFull));
        Assert.Equal("start-demo", cmd.Name);
        Assert.Equal("演示命令", cmd.Desc);
        Assert.Equal(typeof(Fixtures.CmdFull).FullName, cmd.Classname);
        // 所在程序集记简单名,不记文件路径:同一条命令换个路径写法仍是同一条(见 命令身份_…)
        Assert.Equal(TestAsmName, cmd.AsmName);
    }

    [Fact]
    public void 扫描_动作来自方法_参数即选项()
    {
        var cmd = Find(typeof(Fixtures.CmdFull));
        // 动作名=C# 方法名,按名字排序;[Action(Default = true)] 标记默认动作
        Assert.Equal(
            [("Boom", false), ("BoomLines", false), ("Kickoff", false), ("Run", true)],
            cmd.Actions.Select(a => (a.Name, a.Default)));

        var run = cmd.Actions.Single(a => a.Name == "Run");
        Assert.False(run.Raw);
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
    public void 扫描_Help保留原样尾参_Build公开选项对象中的四个选项()
    {
        var metadata = ScanMetadata(typeof(Aix).Assembly.Location);
        Assert.Empty(metadata.Problems);

        var help = Assert.Single(metadata.Commands[typeof(Builtin.Help).FullName!].Actions);
        Assert.True(help.Default);
        Assert.True(help.Raw);
        Assert.Empty(help.Args);

        var build = Assert.Single(metadata.Commands[typeof(Builtin.Build).FullName!].Actions);
        Assert.True(build.Default);
        Assert.False(build.Raw);
        Assert.Equal(["configuration", "noRestore", "property", "target"], build.Args.Select(a => a.Name));
        Assert.Equal(build.Args, Assert.Single(Discover.Resolve(typeof(Builtin.Build))!.Actions).Args.ToArray());
    }

    private sealed class RawVarArgs
    {
        [Action(Default = true, Raw = true)]
        public int Run(string[] args, __arglist)
        {
            return 0;
        }
    }

    [Fact]
    public void 扫描_Raw拒绝固定参数之后的可变参数()
    {
        var real = typeof(RawVarArgs);
        using var mlc = new MetadataLoadContext(new PathAssemblyResolver(Pool()));
        var metadata = mlc.LoadFromAssemblyPath(TestAsm.Location).GetType(real.FullName!, true)!;
        foreach (var type in new[] { real, metadata })
        {
            var error = Assert.Throws<ContractException>(() => Actions.Resolve(type, "raw-demo"));
            Assert.Equal($"{real.FullName}.Run: raw action must take only one string[] parameter", error.Message);
        }
    }

    [Fact]
    public void 扫描_宿主标记由动作声明_元数据和真实类型一致()
    {
        var host = typeof(Fixtures.CmdBare);
        Assert.True(Assert.Single(Find(host).Actions).Host);
        Assert.True(Assert.Single(Discover.Resolve(host)!.Actions).Host);
        var ordinary = typeof(Fixtures.CmdFull);
        Assert.All(Find(ordinary).Actions, action => Assert.False(action.Host));
        Assert.All(Discover.Resolve(ordinary)!.Actions, action => Assert.False(action.Host));
    }

    [Fact]
    public void 扫描_无参数动作得到空参数表()
    {
        var cmd = Find(typeof(Fixtures.CmdBare));
        Assert.Equal("", cmd.Desc);
        var action = Assert.Single(cmd.Actions);
        Assert.Empty(action.Args);
    }

    [Fact]
    public void 扫描_静态类不带动作可当分组容器()
    {
        // static class 在 IL 里就是抽象的:不带动作的节点永不实例化,不需要构造函数,照常登记
        var cmd = Find(typeof(Fixtures.Group));
        Assert.Equal(typeof(Fixtures.Group).FullName, cmd.Classname);
        Assert.Empty(cmd.Actions);
        // 嵌套的子命令各自是一条,父类型记的是容器
        Assert.Equal(typeof(Fixtures.Group).FullName,
            Find(typeof(Fixtures.Group.LeafA)).ParentType);
    }

    [Fact]
    public void 扫描_嵌套子命令挂到外层命令下()
    {
        var group = Roots()["group-demo"];
        // 子命令按名字排序;嵌套来的、Parent 来的、两条来路都给的混在同一棵子树里不分先后
        Assert.Equal(["leaf-a", "leaf-b", "parented"], group.Children.Select(s => s.Name));
        Assert.Equal(typeof(Fixtures.Group.LeafA).FullName, group.Children[0].Classname);
        // 完整路径:根节点等于自己,子节点是"父路径 + 空格 + 自己"
        Assert.Equal("group-demo", group.Path);
        Assert.Equal("group-demo leaf-a", group.Children[0].Path);
    }

    [Fact]
    public void 扫描_Parent把类挂到别处声明的树下()
    {
        // Parented 类不住在 Group 身体里(跨 dll 挂树的等价姿势),不该出现在根表
        var roots = Roots();
        Assert.DoesNotContain("parented", roots.Keys);
        var parented = roots["group-demo"].Children.Single(s => s.Name == "parented");
        Assert.Equal(typeof(Fixtures.Parented).FullName, parented.Classname);
        Assert.Equal("group-demo parented", parented.Path);
    }

    [Fact]
    public void 扫描_容器自己的动作与嵌套子命令并存()
    {
        var cmd = Roots()["mixed-demo"];
        Assert.Equal(["Run"], cmd.Actions.Select(a => a.Name));
        Assert.Equal(["inner"], cmd.Children.Select(s => s.Name));
        Assert.Equal("mixed-demo inner", cmd.Children[0].Path);
    }

    [Theory]
    [InlineData(typeof(Fixtures.CmdOverload), "Run")]
    [InlineData(typeof(Fixtures.CmdCaseOverload), "RUN")]
    public void 扫描_默认动作与显式动作可以同名(Type type, string namedMethod)
    {
        var actions = Find(type).Actions;
        var def = Assert.Single(actions, a => a.Default);
        Assert.Equal("Run", def.Name);
        Assert.Empty(def.Args);
        var named = Assert.Single(actions, a => !a.Default);
        Assert.Equal(namedMethod, named.Name);
        var arg = Assert.Single(named.Args);
        Assert.Equal(("x", "int", true), (arg.Name, arg.Type, arg.Required));
    }

    [Fact]
    public void 扫描_数组参数与标量同规进选项表()
    {
        // 数组与标量一样进 Args 当选项,值走重复键(--words=a --words=b);没给就是空数组,天然可选(Required 恒 false)
        var action = Assert.Single(Find(typeof(Fixtures.CmdWords)).Actions);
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
        var args = Find(typeof(Fixtures.CmdTypes)).Actions.Single(a => a.Name == "Run").Args;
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
        Assert.True(Find(typeof(Fixtures.CmdFull)).Extensible);
        Assert.False(Find(typeof(Fixtures.Group)).Extensible);
        Assert.Equal(["leaf-a", "leaf-b", "parented"], Roots()["group-demo"].Children.Select(s => s.Name));
    }

    [Fact]
    public void 扫描_嵌套在不带注解的普通类里_越过它找带注解的外层()
    {
        // 中间那层只是代码组织,不是命令:叶子挂到最外层的命令下,路径隔过它
        var outer = Roots()["svc-demo"];
        Assert.Equal(typeof(Fixtures.Svc).FullName, outer.Classname);
        var leaf = Assert.Single(outer.Children);
        Assert.Equal(typeof(Fixtures.Svc.Middle.Start).FullName, leaf.Classname);
        Assert.Equal("svc-demo start", leaf.Path);
    }

    [Fact]
    public void 扫描_嵌套与Parent指向同一个类_不算打架()
    {
        // 两条来路都给、指向同一个类 = 一致;记下的父类型就是它,挂进树里与别的子命令一样
        Assert.Equal(typeof(Fixtures.Group).FullName, Find(typeof(Fixtures.Group.LeafB)).ParentType);
        Assert.Equal("group-demo leaf-b", Roots()["group-demo"].Children.Single(s => s.Name == "leaf-b").Path);
    }

    [Fact]
    public void 扫描_隔了一跳的业务基类也算继承Command()
    {
        // CmdShape 继承业务基类(它再继承 Command):沿父链找得到就是命令,不要求直接继承
        Assert.Equal(typeof(Fixtures.CmdShape).FullName, Find(typeof(Fixtures.CmdShape)).Classname);
    }

    [Fact]
    public void 扫描_参数形状面_bool默认true_flags组合_float_枚举数组_默认null()
    {
        var args = Find(typeof(Fixtures.CmdShape)).Actions.Single().Args;
        Assert.Equal(["colors", "features", "flag", "ratio"], args.Select(a => a.Name));

        // 枚举数组的 Type 一栏 = 元素合法值 + [];数组没有默认值一栏
        Assert.Equal(("Red|Blue[]", "", true), (args[0].Type, args[0].Default, args[0].Repeatable));
        // 枚举的合法值按底层值排(None=0, Fast=1, Safe=2,恰好也是声明顺序);flags 组合的默认值换不回名字,退回数字
        Assert.Equal(("None|Fast|Safe", false, "3"), (args[1].Type, args[1].Required, args[1].Default));
        Assert.Equal(("bool", false, "true"), (args[2].Type, args[2].Required, args[2].Default));
        // 默认值为 null:可选,默认值一栏空
        var note = Find(typeof(Fixtures.Nulls)).Actions.Single().Args.Single(a => a.Name == "note");
        Assert.Equal(("string", false, ""), (note.Type, note.Required, note.Default));
        Assert.Equal(("float", false, "0.5"), (args[3].Type, args[3].Required, args[3].Default));
    }

    private static void WithBrokenAssembly(Action<Assembly> check)
    {
        // 仅按需装进可卸载上下文，共用 Default 中的 Aix.Cmd，不污染后续 CLI 启动。
        var context = new AssemblyLoadContext("DiscoverTests.SampleBroken", true);
        try
        {
            check(context.LoadFromAssemblyPath(BrokenSample.DllPath));
        }
        finally
        {
            context.Unload();
        }
    }

    [Fact]
    public void 扫描_真实Type与metadata读出的结果一致()
    {
        AssertSameScan(TestAsm);
        WithBrokenAssembly(AssertSameScan);
    }

    private static void AssertSameScan(Assembly assembly)
    {
        // exe 自己 dll 里的命令走真实 Type,部署目录里的命令走 metadata:两条路读同一个 dll,产出必须一样,
        // 不然同一个命令在树里就是两套形状
        var (realCommands, realProblems) = Scan(assembly.GetTypes());
        var (metaCommands, metaProblems) = ScanMetadata(assembly.Location);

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
        var first = ScanMetadata().Commands[typeof(Fixtures.CmdFull).FullName!];
        var commands = new Dictionary<string, CommandDeclaration> { [first.Classname] = first };
        var problems = new List<string>();

        Discover.Scan([typeof(Fixtures.CmdFull)], commands, problems);

        var problem = Assert.Single(problems);
        Assert.Equal(
            $"command class '{first.Classname}' is declared in both '{TestAsmName}' and '{TestAsmName}'",
            problem);
        Assert.Same(first, commands[first.Classname]);
    }

    [Fact]
    public void 扫描_依赖的程序集不在解析池里_问题带类型与所在程序集()
    {
        AssertMissingReference(TestAsm);
        WithBrokenAssembly(AssertMissingReference);
    }

    private static void AssertMissingReference(Assembly assembly)
    {
        // 用 MLC 自己的 FileNotFoundException 作行尾：既保留全文比对，也不假定机器的 UI 语言。
        var dependency = assembly.GetReferencedAssemblies().Single(a => a.Name == "Aix.Cmd");
        using var mlc = new MetadataLoadContext(new PathAssemblyResolver(Pool("Aix.Cmd.dll")));
        var missing = Assert.Throws<FileNotFoundException>(() => mlc.LoadFromAssemblyName(dependency));
        var (commands, problems) = Scan(mlc.LoadFromAssemblyPath(assembly.Location).GetTypes());
        Assert.Empty(commands);

        // 读取命令特性或解析基类需要 Aix.Cmd 的类型各报一行（包括没有标注特性的派生上下文）。
        var expected = assembly.GetTypes()
            .Where(t => t.IsDefined(typeof(CommandAttribute), false) || InheritsCommand(t) ||
                        t.IsSubclassOf(typeof(CommandContext)))
            .Select(t => $"cannot read type '{t.FullName}' of '{assembly.GetName().Name}': {missing.Message}");
        Assert.Contains(dependency.Name!, missing.Message);
        Assert.Equal(expected.Order(StringComparer.Ordinal), problems.Order(StringComparer.Ordinal));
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

        // 别的程序集里同名同类的是另一条(登记根命令时按重名报错,见 Discover.MergeRoots);名字、类名同理
        Assert.NotEqual(a, new CommandInfo("demo", "Ns.A", "", []) { AsmName = "other" });
        Assert.NotEqual(a, new CommandInfo("demo2", "Ns.A", "", []) { AsmName = "aix" });
        Assert.NotEqual(a, new CommandInfo("demo", "Ns.B", "", []) { AsmName = "aix" });
    }

    [Fact]
    public void 解析_违反契约的命令抛ContractException_句子与扫描记下的同一条()
    {
        // Resolve 自己抛的(aix.dll 里的命令走这条路,异常直接冒到入口收口);
        // Scan 只是接住同一个异常、把同一句话记进问题单子
        WithBrokenAssembly(AssertContracts);
        using var mlc = new MetadataLoadContext(new PathAssemblyResolver(Pool()));
        AssertContracts(mlc.LoadFromAssemblyPath(BrokenSample.DllPath));
    }

    private static void AssertContracts(Assembly assembly)
    {
        foreach (var (name, problem) in BrokenSample.Contracts)
        {
            var type = assembly.GetType(name, true)!;
            var e = Assert.Throws<ContractException>(() => Discover.Resolve(type));
            Assert.Equal(problem, e.Message);
        }
    }
}
