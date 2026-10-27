using System.Reflection;
using System.Runtime.InteropServices;

namespace Aix.Cli.Commands;

// 发现当前目录下所有的 [Command] 模块, 并注册到 aix 程序

public static class Discover
{
    private static (string, string) DiscoverCommand(CustomAttributeData cmd)
    {
        // name 走构造参数([Command("start")]),在 ConstructorArguments 里;命名参数表里没有它
        var ctorArgs = cmd.ConstructorArguments;
        // name is required
        var name = (string)ctorArgs[0].Value!;
        var desc = "";
        foreach (var arg in cmd.NamedArguments)
            if (arg.MemberName == "Desc")
                desc = (string)arg.TypedValue.Value!;

        return (name, desc);
    }

    private static List<OptionInfo> DiscoverOptions(Type type)
    {
        var classname = typeof(OptionAttribute).FullName!;
        // parse options
        var options = new List<OptionInfo>();

        foreach (var prop in type.GetProperties())
        {
            var attr = prop.GetCustomAttributesData()
                .FirstOrDefault(a => a.AttributeType.FullName == classname);
            // 没有 [Option] 的属性是普通属性,不算选项
            if (attr is null) continue;

            var ctorArgs = attr.ConstructorArguments;
            // option name is required
            var name = (string)ctorArgs[0].Value!;
            var opt = new OptionInfo(name);

            // DataType 记属性声明所用的类型名;bool 即开关(不带值),只认这四个类型
            var propType = prop.PropertyType.FullName!;
            opt.DataType = propType switch
            {
                "System.String" => "string",
                "System.Int32" => "int",
                "System.Single" => "float",
                "System.Boolean" => "bool",
                _ => throw new InvalidOperationException(
                    $"{type.FullName}.{prop.Name}: option property type {propType} is not supported"),
            };

            foreach (var arg in attr.NamedArguments)
                if (arg.MemberName == "Desc")
                    opt.Desc = (string)arg.TypedValue.Value!;

            options.Add(opt);
        }

        return options;
    }

    // 从 root 目录下的 dll 中找出 [Command] 信息(只扫 root,pool 里的 exe 旁/运行时 dll 不产出结果)
    // 调用方负责给目录:Hosting 等冷件命令给 exe 旁目录,业务热件命令给 manifest 指的目录
    public static List<CommandInfo> Scan(string root)
    {
        var dlls = Directory.GetFiles(root, "*.dll");

        var pool = dlls
            // aix.exe 所在目录下的 dll
            .Concat(Directory.GetFiles(AppContext.BaseDirectory, "*.dll"))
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

        // 注解按全名字符串匹配:metadata 世界的 Type 对象和真实 Type 对象永远不相等
        var cmdFullname = typeof(CommandAttribute).FullName!;
        var commands = new List<CommandInfo>();

        // 扫描清单只有 root 下的 dll;pool 是"名字→文件"的解析字典,喂给 resolver 用
        foreach (var dll in dlls)
        {
            // MLC 加载的内容, 不进任何 ALC——Default ALC 没多东西，热 ALC 更没碰，进程的程序集表零变化
            // 这里不能 new 注解实例(那要执行构造函数),只能读参数表
            var asm = mlc.LoadFromAssemblyPath(dll);
            foreach (var type in asm.GetTypes())
            {
                // 抽象类造不出实例,不算命令
                if (!type.IsClass || type.IsAbstract) continue;
                var attrs = type.GetCustomAttributesData().ToList();
                var cmd = attrs.FirstOrDefault(a => a.AttributeType.FullName == cmdFullname);
                if (cmd is null) continue;

                var (name, desc) = DiscoverCommand(cmd);
                var options = DiscoverOptions(type);

                var command = new CommandInfo(name, type.FullName!, dll, desc, options);
                commands.Add(command);
            }
        }

        return commands;
    }
}
