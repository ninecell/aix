using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Aix.Cli.Commands;

// 发现 basedir 与 exe 旁目录下所有的 [Command] 模块, 并注册到 aix 程序。
// 契约校验(构造函数/动作/参数)全在本侧:没被调用过的命令也能在启动时暴露问题

public static class Discover
{
    private static readonly StringComparer NoCase = StringComparer.OrdinalIgnoreCase;

    // 递归扫部署目录:进不去的目录(权限)跳过而不是整个扫描报废;不限属性,隐藏的 dll 也算数
    private static readonly EnumerationOptions ScanOptions = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.None
    };

    // 本次扫描覆盖的全部目录(exe 旁 + 部署根的各子目录):执行侧拿来补 Default ALC 的依赖搜索——
    // 分目录部署时命令 dll 引用的包在别的子目录里,默认解析找不到(实测),必须有人指路
    internal static IReadOnlyList<string> Dirs { get; private set; } = [];

    // 扫描清单 = exe 旁 + root 两个目录,exe 旁在前:内建命令(help/version)先注册,
    // root 是调用方给的部署目录(业务命令)——aix 全局安装后不住在部署目录,内建命令只能从自己身边找;
    // exe 旁平铺一层就够(自己的安装目录不搞分层);root 递归全部子目录(部署结构按 libs/apps 分目录放);
    // pool 里的运行时 dll 只做类型解析,不产出结果
    public static (Dictionary<string, CommandInfo> Commands, IReadOnlyList<string> BadDlls) Scan(string root)
    {
        // aix.exe 程序所在目录的 dll
        var aix = Directory.GetFiles(AppContext.BaseDirectory, "*.dll");
        // 环境指定的 BASEDIR 所在目录的 dll(递归查找)
        var apps = Directory.GetFiles(root, "*.dll", ScanOptions);

        // 要扫的:可能带 [Command] 的 dll
        var dlls = UniqueByName(aix.Concat(apps));

        // 扫描目录(只需要包括业务侧的目录, .NET 运行时+shared 框架侧的不需要进扫描目录)
        Dirs = [.. dlls.Select(d => Path.GetDirectoryName(d)!).Distinct(NoCase)];

        // 解析用的:再加上 .NET 自带的,扫到的 dll 引用它们时要能解析出类型(它们自己不扫)。
        // dlls 必须排在前面:池子里同名只能留一条路径,得是扫描时用的那条,反过来 MLC 会报"已加载"
        var pool = UniqueByName(dlls.Concat(DotNetFrameworkDlls()));

        // 使用 MetadataLoadContext 的原因在于:
        // [Command] 是开放给业务系统自行扩展的命令接口
        // 在扫描所有 [Command] 时为了避免业务侧的 dll 也被 Default ALC 加载从而导致在热更时无法释放
        // 在扫描的时候,就不能使用常规的 AssemblyLoadContext 来加载程序集 只能用 MetadataLoadContext
        //
        // PathAssemblyResolver 必须使用全量(含业务侧 + .NET 框架侧) 的所有 dll 路径，原因在于:
        // MetadataLoadContext 被刻意做成与外界隔绝：它解析程序集名字时只问手里这个 resolver，
        // 不落盘搜索、不借 Default ALC 里已加载的东西，名字不在 resolver 的字典里 = 解析直接失败
        // 当我们业务系统中使用了 .NET 框架中的模块(几乎是必然的)，MLC 要获取这些模块的信息时
        // 就必须知道去哪里加载这些模块，所以必须传完整的路径清单
        using var mlc = new MetadataLoadContext(new PathAssemblyResolver(pool));

        var commands = new Dictionary<string, CommandInfo>();
        var nonManaged = new List<string>();

        // pool 是"名字→文件"的解析字典,喂给 resolver 用;扫描清单就是上面那份 dlls
        foreach (var dll in dlls)
        {
            Assembly asm;
            try
            {
                // MLC 加载的内容, 不进任何 ALC
                asm = mlc.LoadFromAssemblyPath(dll);
            }
            // 读不出托管元数据的 dll 抛 BadImageFormatException(实测):
            // 大多是原生库, 也可能是拷到一半/损坏的坏文件。
            // 记下来交给调用方报告
            catch (BadImageFormatException)
            {
                nonManaged.Add(dll);
                continue;
            }

            foreach (var type in asm.GetTypes())
                AddCommand(commands, type, dll);
        }

        return (BuildTree(commands), nonManaged);
    }

    // 按文件名去重,先见者留(文件名 = 程序集简单名):同名 dll 在部署子目录再来一份时,
    // MLC 对同名第二个路径直接 FileLoadException(实测);程序集简单名本就要求全库唯一,
    // 同名不同内容的摆法自身不合法,真撞了会在部署期就该暴露
    private static List<string> UniqueByName(IEnumerable<string> files)
    {
        return [.. files.DistinctBy(Path.GetFileNameWithoutExtension, NoCase)];
    }

    // .NET 框架侧的解析清单:优先用 TPA——进程启动时 .NET 启动器算好的"本进程实际要用的
    // 框架文件"清单(挂 FrameworkReference 后 ASP.NET 框架件全在里面,实测 316 件)。
    // 装在哪、装了几个版本、DOTNET_ROOT 指到哪,启动器都已按 runtimeconfig 算好,
    // 比自己扫目录猜布局可靠。TPA 拿不到的宿主退回扫目录的老办法
    private static IEnumerable<string> DotNetFrameworkDlls()
    {
        // .NET runtime 的 dll
        // 如 C:\Program Files\dotnet\shared\Microsoft.NETCore.App\10.0.11
        // 包含 System.Runtime、System.Console、System.Linq…… 整个基础运行时面，无 ASP.NET、无第三方
        // 使用 dotnet --list-runtimes 可以查看所有 runtime 列表
        // 但具体某个进程启动时只会使用一个 runtime 版本
        var runtime = Directory.GetFiles(RuntimeEnvironment.GetRuntimeDirectory(), "*.dll");

        // .NET 运行时 shared 目录下所有框架
        // (指官方的“共享框架”（shared framework）, 就是上面 runtimeconfig.json 里 framework.name 那个东西：
        //  由 dotnet 安装器装到机器全局、有官方名字、有自己独立版本线的一整套程序集)
        // 如: Microsoft.AspNetCore.App, Microsoft.NETCore.App
        // 版本倒序排，撞名时先进池先见者留（新版本赢）
        var shared = SharedFrameworkDirs().SelectMany(d => Directory.GetFiles(d, "*.dll"));
        var framework = runtime.Concat(shared);

        // TPA: TRUSTED_PLATFORM_ASSEMBLIES
        // 是 .NET 启动器在进程启动时按 runtimeconfig + deps.json 算好的“本进程实际要用的全部框架文件”清单。
        // 优先用它，是因为机器装了哪些框架、装了几个版本、DOTNET_ROOT 指到哪，启动器都已经替你算过一遍，
        // 比自己扫目录猜布局可靠。
        var tpa = AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES");
        if (tpa is not string tpas) return framework;

        var files = tpas.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return files.Length > 0 ? files : framework;
    }

    // TPA 拿不到时的退路:收集机器上全部共享框架目录。GetRuntimeDirectory() 形如
    // <dotnet 根>/shared/Microsoft.NETCore.App/<版本>/,同级还住着 Microsoft.AspNetCore.App
    // 等别的框架(各自可有多个版本);版本倒序,同名 dll 新版本先进池先见者留。
    // 布局不标准就当没有:顶多少喂别的框架的件,NETCore.App 自己那份由 Scan 单独喂着
    private static IEnumerable<string> SharedFrameworkDirs()
    {
        // GetRuntimeDirectory() 与 BaseDirectory 都带尾分隔符(实测),比较前先归一化;
        // TrimEnd 同时保证下面的两级上溯不吃亏(带尾分隔符时 GetDirectoryName 会剥浅一层)
        var runtime = RuntimeEnvironment.GetRuntimeDirectory()
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var app = AppContext.BaseDirectory
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        // 自包含/单文件部署:运行时就住在 app 目录里,机器上没有共享框架目录可扫。
        // 判据用"运行时目录是否就是 app 目录"这个部署性质,不认目录名——
        // 框架名(Microsoft.NETCore.App)是产品偶发事实,布局才是本质
        if (string.Equals(runtime, app, OperatingSystem.IsWindows()
                ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            yield break;

        // 框架依赖部署:运行时目录形如 <dotnet 根>/shared/<框架名>/<版本>/,
        // 再上两级就是 shared 根,里面住着各框架(AspNetCore 等)的各版本
        var shared = Path.GetDirectoryName(Path.GetDirectoryName(runtime));
        if (shared is null) yield break;

        var dirs = new List<(System.Version Ver, string Path)>();
        var options = new EnumerationOptions { IgnoreInaccessible = true };
        foreach (var framework in Directory.EnumerateDirectories(shared, "*", options))
        foreach (var version in Directory.EnumerateDirectories(framework, "*", options))
            if (System.Version.TryParse(Path.GetFileName(version), out var ver))
                dirs.Add((ver, version));

        dirs.Sort((a, b) => b.Ver.CompareTo(a.Ver));
        foreach (var (_, path) in dirs)
            yield return path;
    }

    // 识别一个类型:不是命令直接跳过,是命令就读注解、记父命令、校验、登记。
    // 这一步只收集单类型的静态信息;名字查重、父子挂接都在后面的 BuildTree(那时才看得见全树)
    private static void AddCommand(Dictionary<string, CommandInfo> commands, Type type, string dll)
    {
        // 注解按编译期规矩只能挂类,这里按运行期形状再挡一道(手搓 IL 绕得过编译器)
        if (!type.IsClass) return;

        // 注解按全名字符串匹配:metadata 世界的 Type 对象和真实 Type 对象永远不相等
        var cmd = type.GetCustomAttributesData()
            .FirstOrDefault(a => a.AttributeType.FullName == typeof(CommandAttribute).FullName);
        if (cmd is null) return;

        // name 走构造参数([Command("start")]),在 ConstructorArguments 里;Desc 在命名参数表里
        var name = (string)cmd.ConstructorArguments[0].Value!;
        var desc = "";
        foreach (var arg in cmd.NamedArguments)
            if (arg.MemberName == "Desc")
                desc = (string)arg.TypedValue.Value!;

        // 命令路径按空格分段(入口下钻/help 查找都靠它),名字里带空白没法和路径自洽,扫描期就拦
        if (name.Any(char.IsWhiteSpace))
            throw new Exception(
                $"command name '{name}' ({type.FullName}) must not contain whitespace");

        // 同一个 FullName 已登记:只有"同一程序集的再一份拷贝"(构建输出拷引用、改名部署)才跳过;
        // 不同程序集撞同一个类名 = 有一条命令会无声消失,当场报错点名两条 dll。
        // 类类型的 FullName 必非空(GetTypes 吐出来的 TypeDef 都带名字),! 是放心的
        if (commands.TryGetValue(type.FullName!, out var dup))
        {
            if (type.Assembly.GetName().Name == dup.AsmName) return;
            throw new Exception(
                $"command type '{type.FullName}' found in both '{dup.Dll}' and '{dll}'");
        }

        var actions = DiscoverActions(type, name);

        // 构造契约只对带动作的节点生效:分组节点(只有子命令)永不实例化,不需要构造函数,
        // static class 容器想写也写不出构造函数
        if (actions.Count > 0) ValidateContract(type, name);

        commands.Add(type.FullName!,
            new CommandInfo(name, type.FullName!, dll, desc, actions)
            {
                ParentType = ParentName(type, cmd),
                AsmName = type.Assembly.GetName().Name ?? ""
            });
    }

    // 父命令的两条来路:嵌套(往上找最近的带 [Command] 的外层类)与 Parent=typeof(显式指认)。
    // 两条都给且不是同一个类 = 两个事实源打架,当场报错;一条都没有 = 根命令
    private static string? ParentName(Type type, CustomAttributeData cmd)
    {
        string? parented = null;
        foreach (var arg in cmd.NamedArguments)
            if (arg is { MemberName: "Parent", TypedValue.Value: Type t })
                parented = t.FullName;

        // 嵌套在不带 [Command] 的普通类里只是代码组织,不算父子,要越过它继续往上找
        var declaring = type.DeclaringType;
        while (declaring is not null)
        {
            var nested = declaring.GetCustomAttributesData()
                .Any(a => a.AttributeType.FullName == typeof(CommandAttribute).FullName);
            if (nested)
            {
                if (parented is not null && parented != declaring.FullName)
                    throw new Exception(
                        $"{type.FullName}: nested in '{declaring.FullName}' but Parent points to '{parented}'");
                return parented ?? declaring.FullName;
            }

            declaring = declaring.DeclaringType;
        }

        return parented;
    }

    // 建树:每个节点沿 ParentType 挂到父节点的 Subs 下,查孤儿/环/兄弟重名/与父动作撞名,
    // 回填完整路径;返回根命令表——子命令不出现在根表里,住父节点的 Subs
    internal static Dictionary<string, CommandInfo> BuildTree(Dictionary<string, CommandInfo> commands)
    {
        // 根表按忽略大小写建键:命令名匹配全库一个口径(命令/子命令/动作/选项都不区分)。
        // 连带效果:仅大小写不同的两个名字在这里直接撞键报重名
        var roots = new Dictionary<string, CommandInfo>(NoCase);
        foreach (var node in commands.Values)
        {
            if (node.ParentType is not { } parentType)
            {
                // 根级同名不同类 = 真重名(同类在收集侧已按 FullName 去重);大小写不同也算
                if (!roots.TryAdd(node.Name, node))
                    throw new Exception(
                        $"duplicate command '{node.Name}' found in {node.TypeName} and {roots[node.Name].TypeName}");
                continue;
            }

            if (!commands.TryGetValue(parentType, out var parent))
                throw new Exception(
                    $"command '{node.Name}' ({node.TypeName}): parent type '{parentType}' is not a scanned command");
            if (parent.Subs.Any(s => string.Equals(s.Name, node.Name, StringComparison.OrdinalIgnoreCase)))
                throw new Exception(
                    $"duplicate sub command '{node.Name}' under '{parent.Name}' ({node.TypeName})");
            // 子命令名与父命令自己的动作名撞车:运行期下一个词没法分辨指谁,扫描期就报
            if (parent.Actions.Any(a => string.Equals(a.Name, node.Name, StringComparison.OrdinalIgnoreCase)))
                throw new Exception(
                    $"sub command '{node.Name}' conflicts with action '{node.Name}' of command '{parent.Name}'");
            parent.Subs.Add(node);
        }

        // 子命令排序与动作一致:无论谁显示,顺序都是定的
        foreach (var node in commands.Values)
            node.Subs.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));

        // 从根走一遍:回填路径、查"既无动作又无子命令"的空节点。
        // 孤儿在上面已拦,挂完后还有节点走不到 = 父链成环
        var seen = new HashSet<CommandInfo>();
        foreach (var root in roots.Values) Walk(root, "");
        var lost = commands.Values.Where(n => !seen.Contains(n)).ToList();
        if (lost.Count > 0)
            throw new Exception(
                $"command parent cycle involving: {string.Join(", ", lost.Select(n => n.TypeName))}");
        return roots;

        void Walk(CommandInfo node, string parentPath)
        {
            seen.Add(node);
            node.Path = parentPath == "" ? node.Name : $"{parentPath} {node.Name}";
            if (node.Actions.Count == 0 && node.Subs.Count == 0)
                throw new Exception(
                    $"command '{node.Path}' ({node.TypeName}) has no [Action] method and no sub command");
            foreach (var sub in node.Subs) Walk(sub, node.Path);
        }
    }

    // 命令类契约:public 构造函数收一个 Context——Runner 造实例时递给它,经 Command 基类交给动作方法。
    // 只对带动作的节点生效;分组容器(不带动作)永不实例化不受此限——静态类在 IL 里就是抽象的
    private static void ValidateContract(Type type, string name)
    {
        if (type.IsAbstract)
            throw new Exception(
                $"command '{name}' ({type.FullName}) is abstract and cannot run actions");
        var ok = type.GetConstructors().Any(c =>
            c.GetParameters() is { Length: 1 } ps
            && ps[0].ParameterType.FullName == typeof(Context).FullName);
        if (!ok)
            throw new Exception(
                $"command '{name}' ({type.FullName}) must have a public constructor taking a Context");
    }

    // 动作=类上带 [Action] 的 public 方法;动作名就是方法名,命令行按它匹配(忽略大小写)
    private static List<ActionInfo> DiscoverActions(Type type, string name)
    {
        var actionFullname = typeof(ActionAttribute).FullName!;
        var actions = new List<ActionInfo>();
        foreach (var m in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            var attr = m.GetCustomAttributesData()
                .FirstOrDefault(a => a.AttributeType.FullName == actionFullname);
            if (attr is null) continue;

            // def 走构造参数([Action(true)]),Desc 走命名参数
            var def = (bool)attr.ConstructorArguments[0].Value!;
            var desc = "";
            foreach (var arg in attr.NamedArguments)
                if (arg.MemberName == "Desc")
                    desc = (string)arg.TypedValue.Value!;

            if (!IsIntOrTaskInt(m.ReturnType))
                throw new Exception(
                    $"{type.FullName}.{m.Name}: action must return int or Task<int>");

            actions.Add(new ActionInfo(m.Name, desc, DiscoverArgs(type, m, out var words))
                { Default = def, Words = words });
        }

        // 动作可以为空:分组节点只有子命令(BuildTree 那边查"既无动作又无子命令"的空节点)
        var defaults = actions.Where(a => a.Default).ToList();
        if (defaults.Count > 1)
            throw new Exception(
                $"command '{name}' has multiple default actions: {string.Join(", ", defaults.Select(a => a.Name))}");

        // 动作按名字排好:将来无论谁显示,顺序都是定的
        actions.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return actions;
    }

    // 选项=动作方法的参数:名字/类型来自参数声明,Desc 来自 [Desc],默认值/必填由参数本身表达。
    // 末参 string[] 是例外:它不是选项,是"动作词之后剩余裸词"的兜着口,记到 out words 上
    private static List<ArgInfo> DiscoverArgs(Type type, MethodInfo m, out (string Name, string Desc)? words)
    {
        var descFullname = typeof(DescAttribute).FullName!;
        var args = new List<ArgInfo>();
        words = null;
        var ps = m.GetParameters();
        for (var i = 0; i < ps.Length; i++)
        {
            var p = ps[i];
            var desc = "";
            var attr = p.GetCustomAttributesData()
                .FirstOrDefault(a => a.AttributeType.FullName == descFullname);
            if (attr is not null)
                desc = (string)attr.ConstructorArguments[0].Value!;

            if (p.ParameterType.FullName == "System.String[]")
            {
                // 只许放末位(params 天然末位):后面还有参数就没法说清裸词到哪截止
                if (i != ps.Length - 1)
                    throw new Exception(
                        $"{type.FullName}.{m.Name}: string[] parameter '{p.Name}' must be the last parameter");
                words = (p.Name!, desc);
                continue;
            }

            var t = p.ParameterType.FullName switch
            {
                "System.String" => "string",
                "System.Int32" => "int",
                "System.Int64" => "long",
                "System.Single" => "float",
                "System.Double" => "double",
                "System.Boolean" => "bool",
                // 枚举:Type 一栏直接列合法值,帮助页一眼可见;值的大小写运行期不敏感
                _ when p.ParameterType.IsEnum => string.Join("|", p.ParameterType.GetEnumNames()),
                _ => throw new Exception(
                    $"{type.FullName}.{m.Name}: parameter '{p.Name}' type {p.ParameterType.FullName} is not supported")
            };

            // 必填=没有默认值;默认值取字符串形式给用法页用。
            // MLC 下只能读 RawDefaultValue,DefaultValue 会直接抛
            var required = !p.HasDefaultValue;
            var def = "";
            if (!required && p.RawDefaultValue is { } v)
                def = v switch
                {
                    bool b => b ? "true" : "false",
                    // 枚举常量在 MLC 下按底子类型给值,换回名字给用法页看;
                    // flags 组合/未命名值换不回名字,退回数字
                    _ when p.ParameterType.IsEnum =>
                        p.ParameterType.GetEnumName(v) ?? Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
                    _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""
                };

            args.Add(new ArgInfo(p.Name!, desc, t, required, def));
        }

        // 参数按名字排好:将来无论谁显示,顺序都是定的
        args.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return args;
    }

    // 返回形状只认 int 与 Task<int>(退出码);metadata 世界没有 typeof 可比,仍按全名字符串
    private static bool IsIntOrTaskInt(Type t)
    {
        return t.FullName == "System.Int32"
               || (t.IsGenericType
                   && t.GetGenericTypeDefinition().FullName == "System.Threading.Tasks.Task`1"
                   && t.GetGenericArguments()[0].FullName == "System.Int32");
    }
}
