using System.Reflection;
using System.Runtime.InteropServices;

namespace Aix.Cli.Commands;

// 发现 basedir 与 exe 旁目录下所有的 [Command] 模块, 并注册到 aix 程序。
// 契约校验(构造函数/动作/参数)全在本侧:没被调用过的命令也能在启动时暴露问题

public static class Discover
{
    // 扫描清单 = exe 旁 + root 两个目录,exe 旁在前:内建命令(help/version)先注册,
    // root 是调用方给的部署目录(业务命令)——aix 全局安装后不住在部署目录,内建命令只能从自己身边找;
    // pool 里的运行时 dll 只做类型解析,不产出结果
    public static Dictionary<string, CommandInfo> Scan(string root)
    {
        var dlls = Directory.GetFiles(AppContext.BaseDirectory, "*.dll")
            .Concat(Directory.GetFiles(root, "*.dll"))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var pool = dlls
            // .NET 运行库
            .Concat(Directory.GetFiles(RuntimeEnvironment.GetRuntimeDirectory(), "*.dll"))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        // 使用 MetadataLoadContext 的原因在于:
        // [Command] 是开放给业务系统自行扩展的命令接口
        // 在扫描所有 [Command] 时为了避免业务侧的 dll 也被 Default ALC 加载从而导致在热更时无法释放
        // 在扫描的时候,就不能使用常规的 AssemblyLoadContext 来加载程序集
        // 只能用 MetadataLoadContext
        using var mlc = new MetadataLoadContext(new PathAssemblyResolver(pool));

        var commands = new Dictionary<string, CommandInfo>();

        // pool 是"名字→文件"的解析字典,喂给 resolver 用;扫描清单就是上面那份 dlls
        foreach (var dll in dlls)
        {
            // MLC 加载的内容, 不进任何 ALC——Default ALC 没多东西,热 ALC 更没碰,进程的程序集表零变化
            // 这里不能 new 注解实例(那要执行构造函数),只能读参数表
            var asm = mlc.LoadFromAssemblyPath(dll);
            foreach (var type in asm.GetTypes())
                AddCommand(commands, type, dll);
        }

        return commands;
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

    // 命令类契约:public 构造函数收一个 Context——Runner 造实例时递给它,经 CommandBase 基类交给动作方法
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

            actions.Add(new ActionInfo(m.Name, desc, DiscoverArgs(type, m)) { Default = def });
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

    // 选项=动作方法的参数:名字/类型来自参数声明,Desc 来自 [Desc],默认值/必填由参数本身表达
    private static List<ArgInfo> DiscoverArgs(Type type, MethodInfo m)
    {
        var descFullname = typeof(DescAttribute).FullName!;
        var args = new List<ArgInfo>();
        foreach (var p in m.GetParameters())
        {
            var t = p.ParameterType.FullName switch
            {
                "System.String" => "string",
                "System.Int32" => "int",
                "System.Single" => "float",
                "System.Boolean" => "bool",
                _ => throw new InvalidOperationException(
                    $"{type.FullName}.{m.Name}: parameter '{p.Name}' type {p.ParameterType.FullName} is not supported")
            };
            var desc = "";
            var attr = p.GetCustomAttributesData()
                .FirstOrDefault(a => a.AttributeType.FullName == descFullname);
            if (attr is not null)
                desc = (string)attr.ConstructorArguments[0].Value!;

            args.Add(new ArgInfo(p.Name!, desc, t));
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
