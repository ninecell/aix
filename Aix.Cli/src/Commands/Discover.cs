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

        return (commands, nonManaged);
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
        // GetRuntimeDirectory() 带尾分隔符(实测),不剥掉的话 GetDirectoryName 会把它
        // 当文件名剥浅一层,拿到的是版本目录自己
        var runtime = RuntimeEnvironment.GetRuntimeDirectory()
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var versions = Path.GetDirectoryName(runtime);
        // 自包含/单文件布局下 GetRuntimeDirectory() 是 exe 目录本身,再往上走会把任意
        // 目录里的 dll 误收进池子——只有确实住在 NETCore.App 的版本目录下时才认这层布局
        if (versions is null || Path.GetFileName(versions) != "Microsoft.NETCore.App") yield break;
        var frameworks = Path.GetDirectoryName(versions);
        if (frameworks is null) yield break;

        var dirs = new List<(System.Version Ver, string Path)>();
        var options = new EnumerationOptions { IgnoreInaccessible = true };
        foreach (var framework in Directory.EnumerateDirectories(frameworks, "*", options))
        foreach (var version in Directory.EnumerateDirectories(framework, "*", options))
            if (System.Version.TryParse(Path.GetFileName(version), out var ver))
                dirs.Add((ver, version));

        dirs.Sort((a, b) => b.Ver.CompareTo(a.Ver));
        foreach (var (_, path) in dirs)
            yield return path;
    }

    // 识别一个类型:不是命令直接跳过,是命令就读注解、查重、校验、登记
    private static void AddCommand(Dictionary<string, CommandInfo> commands, Type type, string dll)
    {
        // 抽象类造不出实例,不算命令
        if (!type.IsClass || type.IsAbstract) return;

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

        if (commands.TryGetValue(name, out var dup))
        {
            // 同名不同类 = 真重名,报错;同名同类 = 同一程序集的两份拷贝
            // (部署目录里也放着一份 aix.dll),exe 旁先扫已注册,这里跳过
            if (dup.TypeName != type.FullName)
                throw new InvalidOperationException(
                    $"duplicate command '{name}' found in {type.FullName} and {dup.TypeName}");
            return;
        }

        ValidateContract(type, name);
        commands.Add(name,
            new CommandInfo(name, type.FullName!, dll, desc, DiscoverActions(type, name)));
    }

    // 命令类契约:public 构造函数收一个 Context——Runner 造实例时递给它,经 Command 基类交给动作方法
    private static void ValidateContract(Type type, string name)
    {
        var ok = type.GetConstructors().Any(c =>
            c.GetParameters() is { Length: 1 } ps
            && ps[0].ParameterType.FullName == typeof(Context).FullName);
        if (!ok)
            throw new InvalidOperationException(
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
                throw new InvalidOperationException(
                    $"{type.FullName}.{m.Name}: action must return int or Task<int>");

            actions.Add(new ActionInfo(m.Name, desc, DiscoverArgs(type, m, out var words))
                { Default = def, Words = words });
        }

        if (actions.Count == 0)
            throw new InvalidOperationException(
                $"command '{name}' ({type.FullName}) has no [Action] method");
        var defaults = actions.Where(a => a.Default).ToList();
        if (defaults.Count > 1)
            throw new InvalidOperationException(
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
                    throw new InvalidOperationException(
                        $"{type.FullName}.{m.Name}: string[] parameter '{p.Name}' must be the last parameter");
                words = (p.Name!, desc);
                continue;
            }

            var t = p.ParameterType.FullName switch
            {
                "System.String" => "string",
                "System.Int32" => "int",
                "System.Single" => "float",
                "System.Boolean" => "bool",
                _ => throw new InvalidOperationException(
                    $"{type.FullName}.{m.Name}: parameter '{p.Name}' type {p.ParameterType.FullName} is not supported")
            };

            // 必填=没有默认值;默认值取字符串形式给用法页用。
            // MLC 下只能读 RawDefaultValue,DefaultValue 会直接抛
            var required = !p.HasDefaultValue;
            var def = "";
            if (!required && p.RawDefaultValue is { } v)
                def = v is bool b
                    ? b ? "true" : "false"
                    : Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";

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
