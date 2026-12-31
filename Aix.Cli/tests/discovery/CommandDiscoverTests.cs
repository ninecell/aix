using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Loader;
using Aix.Alc;
using Aix.Cmd;
using Aix.Cmd.Runtime;
using Xunit;

namespace Aix.Cli.Tests;

// 验证读取运行时类型和只读元数据得到相同的命令树及错误信息。
// 说明：有效声明来自测试程序集，无效声明单独放在 SampleBroken.dll 中。
public class CommandDiscoverTests
{
    private static Assembly TestAsm => typeof(CommandDiscoverTests).Assembly;

    // 当前测试程序集的简单名称。
    private static string TestAsmName => TestAsm.GetName().Name!;

    // 包含测试程序集文件的输出目录。
    private static string TestDir => Path.GetDirectoryName(TestAsm.Location)!;

    // 应被识别的全部命令类型，包括非公共命令。
    // 说明：未标记为命令的基类和普通外层类不应出现在结果中。
    private static readonly Type[] Valid =
    [
        typeof(Fixtures.CmdFull), typeof(Fixtures.CmdBare), typeof(Fixtures.CmdNoDefault),
        typeof(Fixtures.CmdWords), typeof(Fixtures.CmdTypes), typeof(Fixtures.CmdSolo),
        typeof(Fixtures.Group), typeof(Fixtures.Group.LeafA), typeof(Fixtures.Group.LeafB),
        typeof(Fixtures.Game), typeof(Fixtures.Game.Build),
        typeof(Fixtures.Parented), typeof(Fixtures.CmdCtorBoom), typeof(Fixtures.CmdOverload),
        typeof(Fixtures.Mixed), typeof(Fixtures.Mixed.Inner), typeof(Fixtures.CmdExit),
        typeof(Fixtures.Gate), typeof(Fixtures.Gate.LeafC), typeof(Fixtures.Deep),
        typeof(Fixtures.Deep.Mid), typeof(Fixtures.Deep.Mid.LeafD), typeof(Fixtures.Svc),
        typeof(Fixtures.Svc.Middle.Start), typeof(Fixtures.Nulls), typeof(Fixtures.CmdShape),
        typeof(Fixtures.CrlfBoom), typeof(Fixtures.CmdCaseOverload), typeof(Fixtures.Startup)
    ];

    // 收集测试输出目录和运行时目录中的程序集路径，用于解析元数据依赖。
    // 说明：同名文件优先使用测试输出目录中的副本，可用 without 排除指定文件来模拟缺少依赖。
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

    // 让原生元数据上下文和实际命令扫描使用相同的契约类型匹配规则。
    internal static CommandTypes Contracts(MetadataLoadContext context) =>
        new(type => context.LoadFromAssemblyName(type.Assembly.GetName()).GetType(type.FullName!, true)!);

    // 只读指定程序集的元数据，返回命令声明和扫描问题。
    // 说明：返回的声明不持有类型对象，关闭元数据上下文后仍可使用。
    private static (Dictionary<string, CommandDeclaration> Commands, List<string> Problems) ScanMetadata(
        string? path = null)
    {
        var target = path ?? TestAsm.Location;
        var assemblies = Assemblies.Scan([TestDir]).Update([target]);
        var name = Assert.IsType<AssemblyImage>(assemblies.GetByFile(target)).Identity.Name;
        using var inspector = assemblies.CreateTypeInspector([name]);
        var commands = new Dictionary<string, CommandDeclaration>();
        var problems = new List<string>();
        var matches = inspector.TypesWithAttribute<CommandAttribute>(problems, type => type.IsClass);
        CommandDiscover.Collect(matches, commands, problems, new CommandTypes(inspector.Resolve));
        return (commands, problems);
    }

    // 用运行时反射独立取得匹配项，和元数据检查器的结果对照。
    internal static IEnumerable<(Type Type, CustomAttributeData Attribute)> RuntimeCommands(Assembly assembly)
    {
        foreach (var type in assembly.GetTypes().Where(type => type.IsClass))
        foreach (var attribute in type.GetCustomAttributesData())
            if (attribute.AttributeType == typeof(CommandAttribute)) yield return (type, attribute);
    }

    // 按类型全名查找有效样例对应的命令声明。
    private static CommandDeclaration Find(Type type)
    {
        return ScanMetadata().Commands[type.FullName!];
    }

    // 根据测试程序集中的有效声明构建命令树并返回根命令表。
    private static CommandTree Roots()
    {
        return CommandDiscover.BuildTree(ScanMetadata().Commands);
    }

    // 按命令树的遍历顺序逐行列出命令，便于比较两次扫描的结果。
    private static List<string> Dump(CommandTree roots)
    {
        var lines = new List<string>();
        foreach (var root in roots)
            DumpNode(root, lines);
        return lines;
    }

    // 依次记录当前命令及其子命令的路径、声明信息、动作和选项。
    private static void DumpNode(CommandInfo cmd, List<string> lines)
    {
        var actions = string.Join("; ", cmd.Actions.Select(a =>
            $"{a.Name}{(a.Default ? "*" : "")}({a.Desc})[" + string.Join(", ", a.Args.Select(p =>
                $"{p.Name}:{p.Type}{(p.Required ? "!" : "")}={p.Default}{(p.Repeatable ? "[]" : "")}")) + "]"));
        lines.Add(
            $"{cmd.Path} | {cmd.Classname} | {cmd.AsmName} | {cmd.Desc} | extensible={cmd.Extensible} | {actions}");
        foreach (var sub in cmd.Children) DumpNode(sub, lines);
    }

    [Fact]
    public void 扫描_合法的全部进表_违约的各记一条问题()
    {
        var (commands, problems) = ScanMetadata();

        Assert.Equal(
            Valid.Select(t => t.FullName!).OrderBy(n => n, StringComparer.Ordinal),
            commands.Keys.OrderBy(n => n, StringComparer.Ordinal));
        Assert.Empty(problems);

        var broken = ScanMetadata(BrokenSample.DllPath);
        Assert.Equal(["SampleBroken.RootA", "SampleBroken.RootA+RootB"],
            broken.Commands.Keys.Order(StringComparer.Ordinal));
        // 无效声明各产生一条问题，不应影响其他类型的收集。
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
        // 程序集简单名称不随文件位置变化，命令信息不应包含文件路径。
        Assert.Equal(TestAsmName, cmd.AsmName);
    }

    [Fact]
    public void 扫描_动作来自方法_参数即选项()
    {
        var cmd = Find(typeof(Fixtures.CmdFull));
        Assert.Equal(
            [("Boom", false), ("BoomLines", false), ("Kickoff", false), ("Run", true)],
            cmd.Actions.Select(a => (a.Name, a.Default)));

        var run = cmd.Actions.Single(a => a.Name == "Run");
        Assert.False(run.Raw);
        Assert.Equal("默认动作", run.Desc);
        // 参数声明顺序为 node、port、debug，帮助信息应按选项名排序，并保留说明和默认值。
        Assert.Equal(
            [
                ("debug", "", "bool", false, "false"),
                ("node", "节点名", "string", false, "game"),
                ("port", "", "int", false, "3600")
            ],
            run.Args.Select(a => (a.Name, a.Desc, a.Type, a.Required, a.Default)));

        // userid 是没有默认值的标量，因此必须指定。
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
        var type = typeof(Builtin.Build);
        var marker = Assert.IsAssignableFrom<CustomAttributeData>(CommandTypes.Runtime.Find<CommandAttribute>(type));
        var declaration = CommandDiscover.Resolve(type, marker, CommandTypes.Runtime);
        Assert.Equal(build.Args, Assert.Single(declaration.Actions).Args.ToArray());
    }

    private sealed class VarArgs
    {
        [Action]
        public int Run(int count, __arglist) => count;
    }

    [Fact]
    public void 扫描_普通动作也拒绝可变参数()
    {
        var real = typeof(VarArgs);
        using var mlc = new MetadataLoadContext(new PathAssemblyResolver(Pool()));
        var metadata = mlc.LoadFromAssemblyPath(TestAsm.Location).GetType(real.FullName!, true)!;
        foreach (var type in new[] { real, metadata })
        {
            var error = Assert.Throws<ContractException>(() => Actions.Resolve(type, "varargs",
                type == real ? CommandTypes.Runtime : Contracts(mlc)));
            Assert.Equal($"{real.FullName}.Run: action must not use varargs", error.Message);
        }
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
            var error = Assert.Throws<ContractException>(() => Actions.Resolve(type, "raw-demo",
                type == real ? CommandTypes.Runtime : Contracts(mlc)));
            Assert.Equal($"{real.FullName}.Run: raw action must take only one string[] parameter", error.Message);
        }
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
        // 静态分组无需创建实例，缺少实例构造函数不应阻止登记。
        var cmd = Find(typeof(Fixtures.Group));
        Assert.Equal(typeof(Fixtures.Group).FullName, cmd.Classname);
        Assert.Empty(cmd.Actions);
        // 嵌套子命令应独立登记，并记录外层命令的类型。
        Assert.Equal(typeof(Fixtures.Group).FullName,
            Find(typeof(Fixtures.Group.LeafA)).ParentType);
    }

    [Fact]
    public void 扫描_嵌套子命令挂到外层命令下()
    {
        var group = Assert.IsType<CommandInfo>(Roots().Get("group-demo"));
        // 无论父命令由嵌套、Parent 还是两者同时指定，子命令都应按名称统一排序。
        Assert.Equal(["leaf-a", "leaf-b", "parented"], group.Children.Select(s => s.Name));
        Assert.Equal(typeof(Fixtures.Group.LeafA).FullName, group.Children[0].Classname);
        Assert.Equal("group-demo", group.Path);
        Assert.Equal("group-demo leaf-a", group.Children[0].Path);
    }

    [Fact]
    public void 扫描_Parent把类挂到别处声明的树下()
    {
        // Parented 未嵌套在 Group 中，但指定了 Parent，因此不应出现在根命令表中。
        var roots = Roots();
        Assert.Null(roots.Get("parented"));
        var parented = Assert.IsType<CommandInfo>(roots.Get("group-demo")).Children.Single(s => s.Name == "parented");
        Assert.Equal(typeof(Fixtures.Parented).FullName, parented.Classname);
        Assert.Equal("group-demo parented", parented.Path);
    }

    [Fact]
    public void 扫描_容器自己的动作与嵌套子命令并存()
    {
        var cmd = Assert.IsType<CommandInfo>(Roots().Get("mixed-demo"));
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
        // 数组选项可以省略，也可以重复指定以提供多个值。
        var action = Assert.Single(Find(typeof(Fixtures.CmdWords)).Actions);
        Assert.Equal(
            [
                ("name", "名字", "string", true),
                ("words", "剩余词", "string[]", false)
            ],
            action.Args.Select(a => (a.Name, a.Desc, a.Type, a.Required)));
        Assert.Equal([false, true], action.Args.Select(a => a.Repeatable));
    }

    [Fact]
    public void 扫描_enum与long_double参数进信息表()
    {
        var args = Find(typeof(Fixtures.CmdTypes)).Actions.Single(a => a.Name == "Run").Args;
        // 枚举默认值有对应名称时，应显示名称而不是数值。
        var mode = args.Single(p => p.Name == "mode");
        Assert.Equal("Debug|Release", mode.Type);
        Assert.Equal("Release", mode.Default);
        Assert.Equal("long", args.Single(p => p.Name == "count").Type);
        Assert.Equal("double", args.Single(p => p.Name == "ratio").Type);
        Assert.Equal("int[]", args.Single(p => p.Name == "ids").Type);
    }

    [Fact]
    public void 扫描_Extensible读自注解_默认开放()
    {
        // group-demo 禁止跨程序集扩展，但仍可接受同一程序集中的子命令。
        Assert.True(Find(typeof(Fixtures.CmdFull)).Extensible);
        Assert.False(Find(typeof(Fixtures.Group)).Extensible);
        Assert.Equal(["leaf-a", "leaf-b", "parented"], Assert.IsType<CommandInfo>(Roots().Get("group-demo")).Children.Select(s => s.Name));
    }

    [Fact]
    public void 扫描_嵌套在不带注解的普通类里_越过它找带注解的外层()
    {
        // 普通外层类不是命令，不应出现在子命令路径中。
        var outer = Assert.IsType<CommandInfo>(Roots().Get("svc-demo"));
        Assert.Equal(typeof(Fixtures.Svc).FullName, outer.Classname);
        var leaf = Assert.Single(outer.Children);
        Assert.Equal(typeof(Fixtures.Svc.Middle.Start).FullName, leaf.Classname);
        Assert.Equal("svc-demo start", leaf.Path);
    }

    [Fact]
    public void 扫描_嵌套与Parent指向同一个类_不算打架()
    {
        Assert.Equal(typeof(Fixtures.Group).FullName, Find(typeof(Fixtures.Group.LeafB)).ParentType);
        Assert.Equal("group-demo leaf-b", Assert.IsType<CommandInfo>(Roots().Get("group-demo")).Children.Single(s => s.Name == "leaf-b").Path);
    }

    [Fact]
    public void 扫描_隔了一跳的业务基类也算继承Command()
    {
        Assert.Equal(typeof(Fixtures.CmdShape).FullName, Find(typeof(Fixtures.CmdShape)).Classname);
    }

    [Fact]
    public void 扫描_参数形状面_bool默认true_flags组合_float_枚举数组_默认null()
    {
        var args = Find(typeof(Fixtures.CmdShape)).Actions.Single().Args;
        Assert.Equal(["colors", "features", "flag", "ratio"], args.Select(a => a.Name));

        Assert.Equal(("Red|Blue[]", "", true), (args[0].Type, args[0].Default, args[0].Repeatable));
        // 枚举按数值顺序列出名称；组合默认值没有对应的名称时显示数字。
        Assert.Equal(("None|Fast|Safe", false, "3"), (args[1].Type, args[1].Required, args[1].Default));
        Assert.Equal(("bool", false, "true"), (args[2].Type, args[2].Required, args[2].Default));
        // 默认值为 null 时选项可省略，帮助中不显示默认值。
        var note = Find(typeof(Fixtures.Nulls)).Actions.Single().Args.Single(a => a.Name == "note");
        Assert.Equal(("string", false, ""), (note.Type, note.Required, note.Default));
        Assert.Equal(("float", false, "0.5"), (args[3].Type, args[3].Required, args[3].Default));
    }

    // 在可卸载的上下文中检查无效命令样例，检查结束后请求卸载。
    private static void WithBrokenAssembly(Action<Assembly> check)
    {
        // 复用默认上下文中的 Aix.Cmd，避免为测试样例加载另一套命令类型。
        var context = new AssemblyLoadContext("CommandDiscoverTests.SampleBroken", true);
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

    // 比较同一程序集的运行时类型与元数据扫描结果，包括错误、命令名称和树中各项说明。
    private static void AssertSameScan(Assembly assembly)
    {
        var realCommands = new Dictionary<string, CommandDeclaration>();
        var realProblems = new List<string>();
        CommandDiscover.Collect(RuntimeCommands(assembly), realCommands, realProblems, CommandTypes.Runtime);
        var (metaCommands, metaProblems) = ScanMetadata(assembly.Location);

        Assert.Equal(metaProblems.OrderBy(p => p, StringComparer.Ordinal),
            realProblems.OrderBy(p => p, StringComparer.Ordinal));
        Assert.Equal(metaCommands.Keys.OrderBy(k => k, StringComparer.Ordinal),
            realCommands.Keys.OrderBy(k => k, StringComparer.Ordinal));
        // CommandInfo.Equals 不比较说明或动作，需展开命令树才能发现这些差异。
        Assert.Equal(Dump(CommandDiscover.BuildTree(metaCommands)), Dump(CommandDiscover.BuildTree(realCommands)));
    }

    [Fact]
    public void 扫描_同一个类全名进了两次_记一条问题()
    {
        // 用同一测试程序集重复收集一个类，错误中两处程序集名应相同，先收集的声明应保留。
        var first = ScanMetadata().Commands[typeof(Fixtures.CmdFull).FullName!];
        var commands = new Dictionary<string, CommandDeclaration> { [first.Classname] = first };
        var problems = new List<string>();

        var match = Assert.Single(RuntimeCommands(TestAsm), item => item.Type == typeof(Fixtures.CmdFull));
        CommandDiscover.Collect([match], commands, problems, CommandTypes.Runtime);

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

    // 模拟缺少 Aix.Cmd，核对每个受影响类型及其所在程序集的错误信息。
    private static void AssertMissingReference(Assembly assembly)
    {
        // 使用实际抛出的文件缺失消息进行全文比较，避免依赖操作系统的显示语言。
        var dependency = assembly.GetReferencedAssemblies().Single(a => a.Name == "Aix.Cmd");
        using var mlc = new MetadataLoadContext(new PathAssemblyResolver(Pool("Aix.Cmd.dll")));
        var missing = Assert.Throws<FileNotFoundException>(() => mlc.LoadFromAssemblyName(dependency));
        var files = Assemblies.FromFiles([assembly.Location]);
        var error = Assert.Throws<AlcException>(() => CommandDiscover.Scan(files));

        // 只检查有命令声明的类型，未标记的基类和上下文不应因缺少契约而报错。
        var expected = assembly.GetTypes()
            .Where(t => t.IsDefined(typeof(CommandAttribute), false))
            .Select(t => $"cannot read type '{t.FullName}' of '{assembly.GetName().Name}': {missing.Message}");
        Assert.Contains(dependency.Name!, missing.Message);
        Assert.Equal(expected.Order(StringComparer.Ordinal), error.Problems.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void 命令身份_名字类名程序集相同即同一条()
    {
        // 说明文字不是命令标识的一部分，修改它不影响相等性。
        var a = new CommandInfo("demo", "Ns.A", "", []) { AsmName = "aix" };
        var b = new CommandInfo("demo", "Ns.A", "描述不同也不算", []) { AsmName = "aix" };
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());

        // 修改命令名、类全名或程序集简单名称中的任意一项，结果都应不相等。
        Assert.NotEqual(a, new CommandInfo("demo", "Ns.A", "", []) { AsmName = "other" });
        Assert.NotEqual(a, new CommandInfo("demo2", "Ns.A", "", []) { AsmName = "aix" });
        Assert.NotEqual(a, new CommandInfo("demo", "Ns.B", "", []) { AsmName = "aix" });
    }

    [Fact]
    public void 解析_违反契约的命令抛ContractException_句子与扫描记下的同一条()
    {
        // 单独解析类型时抛出的错误与批量扫描记录的问题应使用同一条消息。
        WithBrokenAssembly(assembly => AssertContracts(assembly, CommandTypes.Runtime));
        using var mlc = new MetadataLoadContext(new PathAssemblyResolver(Pool()));
        AssertContracts(mlc.LoadFromAssemblyPath(BrokenSample.DllPath), Contracts(mlc));
    }

    // 逐个解析无效样例，按类全名核对命令声明错误。
    private static void AssertContracts(Assembly assembly, CommandTypes contracts)
    {
        foreach (var (name, problem) in BrokenSample.Contracts)
        {
            var type = assembly.GetType(name, true)!;
            var attribute = Assert.IsAssignableFrom<CustomAttributeData>(contracts.Find<CommandAttribute>(type));
            var e = Assert.Throws<ContractException>(() => CommandDiscover.Resolve(type, attribute, contracts));
            Assert.Equal(problem, e.Message);
        }
    }
}
