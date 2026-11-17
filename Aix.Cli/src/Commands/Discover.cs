using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Aix.Cli.Commands;

// 发现 basedir 与 exe 旁目录下所有的 [Command] 模块, 并注册到 aix 程序。
// 契约校验(构造函数/动作/参数)全在本侧:没被调用过的命令也能在启动时暴露问题

public static class Discover
{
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

    // 本次扫描跳过的读不出托管元数据的 dll(原生库/坏文件)路径:调用方拿来在启动时报告,
    // 静默跳过会让"命令没扫到"变成悬案
    internal static IReadOnlyList<string> NonManaged { get; private set; } = [];

    // 扫描清单 = exe 旁 + root 两个目录,exe 旁在前:内建命令(help/version)先注册,
    // root 是调用方给的部署目录(业务命令)——aix 全局安装后不住在部署目录,内建命令只能从自己身边找;
    // exe 旁平铺一层就够(自己的安装目录不搞分层);root 递归全部子目录(部署结构按 libs/apps 分目录放);
    // pool 里的运行时 dll 只做类型解析,不产出结果
    public static Dictionary<string, CommandInfo> Scan(string root)
    {
        NonManaged = [];

        // 扫描清单同样按文件名去重(先见者留):同名 dll 在部署子目录再来一份时,
        // MLC 对同名第二个路径直接 FileLoadException(实测);程序集简单名本就要求全库唯一,
        // 同名不同内容的摆法自身不合法,真撞了会在部署期就该暴露
        var dlls = Directory.GetFiles(AppContext.BaseDirectory, "*.dll")
            .Concat(Directory.GetFiles(root, "*.dll", ScanOptions))
            .GroupBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();
        Dirs = dlls.Select(d => Path.GetDirectoryName(d)!)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        // pool 按文件名去重(文件名 = 程序集简单名):同名 dll 在 exe 旁和部署子目录各有一份时
        // (构建输出会把引用拷进 libs),PathAssemblyResolver 的 名字→路径 表撞键,
        // 别的 dll 解析这个引用就 FileLoadException 崩整个扫描(实测);顺序 exe 旁在前,先见者留
        var pool = dlls
            // 框架件(Microsoft.Extensions.* 等不住在 NETCore.App 里的)必须喂进池子,
            // 不然扫到引用它们的 dll 会在解析特性类型时直接崩(实测);
            // 部署树的同名件排在前,树上的版本优先
            .Concat(FrameworkDlls())
            .GroupBy(Path.GetFileNameWithoutExtension, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .ToList();

        // 使用 MetadataLoadContext 的原因在于:
        // [Command] 是开放给业务系统自行扩展的命令接口
        // 在扫描所有 [Command] 时为了避免业务侧的 dll 也被 Default ALC 加载从而导致在热更时无法释放
        // 在扫描的时候,就不能使用常规的 AssemblyLoadContext 来加载程序集
        // 只能用 MetadataLoadContext
        using var mlc = new MetadataLoadContext(new PathAssemblyResolver(pool));

        var commands = new Dictionary<string, CommandInfo>();
        var nonManaged = new List<string>();

        // pool 是"名字→文件"的解析字典,喂给 resolver 用;扫描清单就是上面那份 dlls
        foreach (var dll in dlls)
        {
            // MLC 加载的内容, 不进任何 ALC——Default ALC 没多东西,热 ALC 更没碰,进程的程序集表零变化
            // 这里不能 new 注解实例(那要执行构造函数),只能读参数表。
            // 读不出托管元数据的 dll 抛 BadImageFormatException(实测):大多是原生库——
            // 业务侧带原生 dll 进部署树是常事;也可能是拷到一半/损坏的坏文件。跳过、
            // 记下来交给调用方报告,不当静默——命令 dll 坏了也会走这条路,报告会说清是谁
            Assembly asm;
            try
            {
                asm = mlc.LoadFromAssemblyPath(dll);
            }
            catch (BadImageFormatException)
            {
                nonManaged.Add(dll);
                continue;
            }

            foreach (var type in asm.GetTypes())
                AddCommand(commands, type, dll);
        }

        NonManaged = nonManaged;
        return commands;
    }

    // 框架侧的解析清单:优先用 TPA——进程启动时 .NET 启动器算好的"本进程实际要用的
    // 框架文件"清单(挂 FrameworkReference 后 ASP.NET 框架件全在里面,实测 316 件)。
    // 装在哪、装了几个版本、DOTNET_ROOT 指到哪,启动器都已按 runtimeconfig 算好,
    // 比自己扫目录猜布局可靠。TPA 拿不到的宿主退回扫目录的老办法
    private static IEnumerable<string> FrameworkDlls()
    {
        if (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") is string tpa)
        {
            var files = tpa.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (files.Length > 0) return files;
        }

        return Directory.GetFiles(RuntimeEnvironment.GetRuntimeDirectory(), "*.dll")
            .Concat(SharedFrameworkDirs().SelectMany(d => Directory.GetFiles(d, "*.dll")));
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
                def = v is bool b ? (b ? "true" : "false")
                    : Convert.ToString(v, CultureInfo.InvariantCulture) ?? "";

            args.Add(new ArgInfo(p.Name!, desc, t, required, def));
        }

        // 参数按名字排好:将来无论谁显示,顺序都是定的
        args.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return args;
    }

    // 返回形状只认 int 与 Task<int>(退出码);metadata 世界没有 typeof 可比,仍按全名字符串
    private static bool IsIntOrTaskInt(Type t) =>
        t.FullName == "System.Int32"
        || (t.IsGenericType
            && t.GetGenericTypeDefinition().FullName == "System.Threading.Tasks.Task`1"
            && t.GetGenericArguments()[0].FullName == "System.Int32");
}
