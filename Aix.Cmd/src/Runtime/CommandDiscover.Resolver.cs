using System.Reflection;

namespace Aix.Cmd.Runtime;

// 识别单个类型上的 [Command]，读取命令声明并检查它是否符合约定。
internal static partial class CommandDiscover
{
    // 读取并检查指定类型的命令声明，不是命令时返回 null。
    // 说明：扫描的是程序集中的类定义，可用类全名标识命令，无需保留类型对象。
    public static CommandDeclaration? Resolve(Type type)
    {
        // 即使程序集不是由 C# 编译器生成，也只接受类上的命令声明。
        if (!type.IsClass) return null;

        // 只读元数据中的类型与运行时类型不能直接比较，因此按特性的全名匹配。
        var cmd = type.GetCustomAttributesData()
            .FirstOrDefault(a =>
                a.AttributeType.FullName == typeof(CommandAttribute).FullName
            );
        if (cmd is null) return null;

        // 命令名是必填的构造参数；元数据只记录显式指定的命名参数，其余沿用特性的默认值。
        var name = (string)cmd.ConstructorArguments[0].Value!;
        var desc = "";
        var extensible = CommandAttribute.DefaultExtensible;
        foreach (var arg in cmd.NamedArguments)
            switch (arg.MemberName)
            {
                case "Desc":
                    desc = (string)arg.TypedValue.Value!;
                    break;
                case "Extensible":
                    extensible = (bool)arg.TypedValue.Value!;
                    break;
            }

        if (string.IsNullOrEmpty(name))
            throw new ContractException($"command name '' ({type.FullName}) must not be empty");

        // 命令路径以空白分隔各级名称，名称本身不能含空白。
        if (name.Any(char.IsWhiteSpace))
            throw new ContractException($"command name '{name}' ({type.FullName}) must not contain whitespace");

        var actions = Actions.Resolve(type, name);

        // 仅用于分组的命令不会被实例化，因此可以是静态类。
        if (actions.Count > 0) ValidateContract(type, name);

        return new CommandDeclaration(name, type.FullName!, desc, actions)
        {
            ParentType = ParentName(type, cmd),
            AsmName = type.Assembly.GetName().Name ?? "",
            Extensible = extensible,
            ForwardChildren = cmd.NamedArguments.Any(a =>
                a.MemberName == nameof(CommandAttribute.ForwardChildren) && a.TypedValue.Value is true)
        };
    }

    // 确定父命令的类全名，根命令返回 null。
    // 注意：同时指定 Parent 和嵌套关系时，Parent 必须指向最近的外层命令。
    private static string? ParentName(Type type, CustomAttributeData cmd)
    {
        string? parented = null;
        foreach (var arg in cmd.NamedArguments)
            if (arg is { MemberName: "Parent", TypedValue.Value: Type t })
                parented = t.FullName;

        // 普通外层类只用于组织代码，不参与命令的父子关系。
        var declaring = type.DeclaringType;
        while (declaring is not null)
        {
            var nested = declaring.GetCustomAttributesData()
                .Any(a => a.AttributeType.FullName == typeof(CommandAttribute).FullName);
            if (nested)
            {
                if (parented is not null && parented != declaring.FullName)
                    throw new ContractException(
                        $"{type.FullName}: nested in '{declaring.FullName}' but Parent points to '{parented}'");
                return parented ?? declaring.FullName;
            }

            declaring = declaring.DeclaringType;
        }

        return parented;
    }

    // 检查带动作的命令类能否用命令上下文创建实例。
    // 说明：类必须继承 Command，并提供仅接收一个 CommandContext 参数的公共构造函数。
    private static void ValidateContract(Type type, string name)
    {
        if (type.IsAbstract)
            throw new ContractException(
                $"command '{name}' ({type.FullName}) is abstract and cannot run actions");
        // 外层类也可能引入未指定的类型参数。即使构造函数匹配，开放泛型仍不能实例化。
        if (type.ContainsGenericParameters)
            throw new ContractException(
                $"command '{name}' ({type.FullName}) is an open generic type and cannot run actions");
        if (!InheritsCommand(type))
            throw new ContractException(
                $"command '{name}' ({type.FullName}) does not inherit from Command");
        var ok = type.GetConstructors().Any(c =>
            c.GetParameters() is { Length: 1 } ps
            && ps[0].ParameterType.FullName == typeof(CommandContext).FullName);
        if (!ok)
            throw new ContractException(
                $"command '{name}' ({type.FullName}) must have a public constructor taking a Context");
    }

    // 判断类型是否直接或间接继承 Command。
    // 说明：按基类全名比较，兼容只读元数据和运行时类型。
    private static bool InheritsCommand(Type type)
    {
        for (var t = type.BaseType; t is not null; t = t.BaseType)
            if (t.FullName == typeof(Command).FullName)
                return true;
        return false;
    }
}
