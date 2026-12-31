using System.Reflection;

namespace Aix.Cmd.Runtime;

// 在同一反射上下文中识别命令契约，避免把其他程序集里的同名类型当成框架类型。
// 说明：按需解析，缺少依赖时由正在检查的命令报告错误，不提前中断整次扫描。
internal sealed class CommandTypes(Func<Type, Type>? resolve)
{
    // 执行动作时直接使用运行时类型，不需要元数据转换。
    internal static readonly CommandTypes Runtime = new(null);

    // 仅缓存本次扫描用过的契约，命令树不保留元数据类型。
    private readonly Dictionary<Type, Type> _resolved = [];

    // 取得当前上下文中的契约类型，用于检查继承关系和方法签名。
    internal Type Resolve(Type contract)
    {
        if (resolve is null) return contract;
        if (_resolved.TryGetValue(contract, out var type)) return type;
        type = resolve(contract);
        _resolved.Add(contract, type);
        return type;
    }

    // 按检查环境中的类型身份匹配契约。类型转发后实际定义程序集可能与运行时不同。
    internal bool Is<T>(Type type)
    {
        var contract = typeof(T);
        if (resolve is null) return type == contract;
        if (type.FullName != contract.FullName) return false;
        // 旧命令库可能没有可选特性。实际声明的类型已由调用方读取，缺少它的依赖仍会报错。
        try { return type == Resolve(contract); }
        catch (TypeLoadException) when (contract == typeof(DescAttribute) || contract == typeof(OptionsAttribute))
        {
            return false;
        }
    }

    // 为扫描和执行选择同一个公共构造函数，只接受一个 CommandContext 参数。
    // 说明：可变参数构造函数也可能只有一个固定参数，不能只按参数列表匹配。
    internal ConstructorInfo? Constructor(Type command)
    {
        // 命中后不再读取其他重载的签名，以免引入执行此命令不需要的依赖。
        return command.GetConstructors().FirstOrDefault(c =>
            (c.CallingConvention & CallingConventions.VarArgs) == 0 &&
            c.GetParameters() is [var parameter] && Is<CommandContext>(parameter.ParameterType));
    }

    // 读取命令、动作、选项或说明的唯一声明，未标注时返回 null，不执行特性构造函数。
    internal CustomAttributeData? Find<T>(MemberInfo member) where T : Attribute
    {
        return Find<T>(member.GetCustomAttributesData(), member, null);
    }

    internal CustomAttributeData? Find<T>(ParameterInfo parameter) where T : Attribute
    {
        return Find<T>(parameter.GetCustomAttributesData(), parameter.Member, parameter.Name);
    }

    private CustomAttributeData? Find<T>(IList<CustomAttributeData> attributes, MemberInfo member, string? parameterName)
        where T : Attribute
    {
        CustomAttributeData? found = null;
        foreach (var attribute in attributes)
        {
            if (!Is<T>(attribute.AttributeType)) continue;
            if (found is not null)
            {
                var location = member is Type type ? type.FullName : $"{member.DeclaringType?.FullName}.{member.Name}";
                if (parameterName is not null) location += $": parameter '{parameterName}'";
                throw new ContractException($"{location}: duplicate {typeof(T).Name}");
            }
            found = attribute;
        }
        return found;
    }
}
