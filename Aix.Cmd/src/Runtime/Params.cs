using System.Globalization;
using System.Reflection;

namespace Aix.Cmd.Runtime;

// 检查动作的参数和返回类型，并生成命令行选项说明。
internal static class Params
{
    // 将参数类型全名映射为帮助页显示的类型名。
    private static readonly Dictionary<string, string> Mapping = new()
    {
        ["System.String"] = "string",
        ["System.Int32"] = "int",
        ["System.Int64"] = "long",
        ["System.Single"] = "float",
        ["System.Double"] = "double",
        ["System.Boolean"] = "bool"
    };

    // 查找并校验动作所用的选项构造函数，未使用 [Options] 时返回 null。
    // 说明：扫描和执行使用相同的选择规则，检查时不创建特性或选项对象。
    internal static ConstructorInfo? OptionsConstructor(MethodInfo method)
    {
        var parameters = method.GetParameters();
        var p = Array.Find(parameters, p => HasOptions(p.ParameterType));
        if (p is null) return null;

        // 动作来自命令类声明的方法，因此存在声明类型。
        var action = $"{method.DeclaringType!.FullName}.{method.Name}";
        if ((method.CallingConvention & CallingConventions.VarArgs) != 0)
            throw new ContractException($"{action}: action must not use varargs");
        if (parameters.Length != 1)
            throw new ContractException($"{action}: an [Options] parameter must be the only action parameter");
        RejectCustomConstant(p, action);
        if (p.ParameterType.IsByRef || p.IsOptional || p.HasDefaultValue)
            throw new ContractException(
                $"{action}: [Options] parameter '{p.Name}' must be required and passed by value");

        return ValidateOptionsConstructor(action, p.ParameterType);
    }

    // 检查选项类型及其唯一的公共实例构造函数，返回可用于绑定的构造函数。
    private static ConstructorInfo ValidateOptionsConstructor(string action, Type t)
    {
        var scope = $"{action}: [Options] type '{t.FullName ?? t.Name}'";
        if ((!t.IsClass && !t.IsValueType) || t.IsAbstract || t.ContainsGenericParameters ||
            t.GetCustomAttributesData().Any(a =>
                a.AttributeType.FullName == "System.Runtime.CompilerServices.IsByRefLikeAttribute"))
            throw new ContractException($"{scope} must be a concrete, closed class or non-ref struct");

        var ctors = t.GetConstructors(BindingFlags.Public | BindingFlags.Instance);
        if (ctors is not [var ctor] || ctor.GetParameters() is not { Length: > 0 } options)
            throw new ContractException(
                $"{scope} must have exactly one public instance constructor and it must take parameters");
        if ((ctor.CallingConvention & CallingConventions.VarArgs) != 0)
            throw new ContractException($"{scope} constructor must not use varargs");

        foreach (var option in options)
        {
            if (HasOptions(option.ParameterType))
                throw new ContractException(
                    $"{scope} constructor parameter '{option.Name}' must not use nested [Options]");
            if (string.IsNullOrEmpty(option.Name))
                throw new ContractException($"{scope} constructor parameters must be named");
            RejectCustomConstant(option, scope);
        }

        return ctor;
    }

    // 拒绝使用自定义常量特性提供的参数默认值。
    // 注意：运行时仅查询 HasDefaultValue 就可能执行 CustomConstantAttribute.Value，而只读元数据扫描不会。
    private static void RejectCustomConstant(ParameterInfo p, string scope)
    {
        foreach (var attr in p.GetCustomAttributesData())
            for (var t = attr.AttributeType; t is not null; t = t.BaseType)
                if (t.FullName == typeof(System.Runtime.CompilerServices.CustomConstantAttribute).FullName)
                    throw new ContractException(
                        $"{scope}: parameter '{p.Name}' must not use a custom constant default");
    }

    // 判断参数类型是否标有 [Options]。
    private static bool HasOptions(Type t)
    {
        // 引用参数的特性在元素类型上，识别后仍需拒绝按引用传递的选项对象。
        if (t.IsByRef) t = t.GetElementType()!;
        if (t.HasElementType || t.IsGenericParameter || t.IsFunctionPointer || t.IsEnum ||
            (t.FullName is { } name && Mapping.ContainsKey(name))) return false;
        return t.GetCustomAttributesData().Any(a => a.AttributeType.FullName == typeof(OptionsAttribute).FullName);
    }

    // 从动作参数或选项构造函数参数生成按名称排序的选项说明。
    // 说明：未声明默认值的标量必填。数组可以重复指定，省略时优先使用声明的默认值，否则使用空数组。
    internal static List<ArgInfo> Resolve(Type type, MethodInfo m)
    {
        var parameters = OptionsConstructor(m)?.GetParameters() ?? m.GetParameters();
        CheckNames(type, m, parameters);

        var args = (from p in parameters
                let isArray = p.ParameterType.IsArray
                let required = !p.HasDefaultValue && !isArray
                let desc = GetDesc(p)
                let alias = GetDisplayName(type, m, p)
                let def = GetDefault(p)
                select new ArgInfo(OptionName(p), desc, alias, required, def, isArray))
            .ToList();

        // 固定帮助页的选项顺序，使其不受参数声明顺序影响。
        args.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return args;
    }

    // 检查每个选项都有名称，且忽略大小写后名称仍唯一。
    // 说明：错误信息保留参数名的原始大小写，以便区分 x 和 X。
    private static void CheckNames(Type type, MethodInfo m, ParameterInfo[] parameters)
    {
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < parameters.Length; i++)
        {
            var p = parameters[i];
            if (string.IsNullOrEmpty(p.Name))
                throw new ContractException($"{type.FullName}.{m.Name}: action parameter #{i + 1} must be named");
            if (!seen.TryAdd(p.Name, p.Name))
                throw new ContractException(
                    $"{type.FullName}.{m.Name}: duplicate parameter '{seen[p.Name]}' and '{p.Name}'");
        }
    }

    // 将参数名的首字母转为小写，得到帮助页和错误信息中的选项名。
    // 说明：绑定时仍按原参数名匹配，不区分大小写。
    internal static string OptionName(ParameterInfo p)
    {
        // CheckNames 已排除没有名称的参数。
        var name = p.Name!;
        return char.IsUpper(name[0]) ? char.ToLowerInvariant(name[0]) + name[1..] : name;
    }

    // 读取参数的 [Desc] 说明，未指定时返回空字符串。
    private static string GetDesc(ParameterInfo p)
    {
        var attr = p.GetCustomAttributesData()
            .FirstOrDefault(a => a.AttributeType.FullName == typeof(DescAttribute).FullName);
        return attr is null ? "" : (string)attr.ConstructorArguments[0].Value!;
    }

    // 将参数默认值转换为帮助页显示的文本。
    // 注意：只读元数据上下文不支持 DefaultValue，须读取 RawDefaultValue。
    private static string GetDefault(ParameterInfo p)
    {
        // 数组、未指定的默认值和 null 都不显示默认值。
        if (p.ParameterType.IsArray) return "";
        if (!p.HasDefaultValue || p.RawDefaultValue is not { } v) return "";
        return v switch
        {
            bool b => b ? "true" : "false",
            // 元数据中的枚举常量是数值；没有对应名称的组合值保留数字形式。
            _ when p.ParameterType.IsEnum =>
                p.ParameterType.GetEnumName(v) ?? Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
            _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""
        };
    }

    // 判断动作是否以 int 或 Task<int> 返回退出码。
    // 说明：只读元数据中的类型与运行时类型不能直接比较，改用全名匹配。
    internal static bool IsIntOrTaskInt(Type t)
    {
        return t.FullName == "System.Int32"
               || (t.IsGenericType
                   && t.GetGenericTypeDefinition().FullName == "System.Threading.Tasks.Task`1"
                   && t.GetGenericArguments()[0].FullName == "System.Int32");
    }

    // 生成帮助页中的选项类型名称，不支持的类型在扫描时报告。
    // 说明：枚举列出可选名称，数组在元素类型名后加 []。
    private static string GetDisplayName(Type type, MethodInfo m, ParameterInfo p)
    {
        var t = p.ParameterType;
        if (!t.IsArray) return ElementName(t) ?? throw Unsupported(type, m, p);

        // 重复选项只能表示一维数组，不能表示多维或交错数组。
        return t.GetArrayRank() == 1 && t.GetElementType() is { } elem && ElementName(elem) is { } shown
            ? shown + "[]"
            : throw Unsupported(type, m, p);
    }

    // 获取标量或数组元素的显示名称，不支持时返回 null。
    private static string? ElementName(Type t)
    {
        var typeName = t.FullName;
        if (typeName is not null && Mapping.TryGetValue(typeName, out var alias)) return alias;
        if (t.IsEnum) return string.Join("|", t.GetEnumNames());
        return null;
    }

    // 为不支持的参数类型创建命令声明错误。
    // 说明：报告完整类型，避免把不支持的 int[][] 误报为不支持 int[]。
    private static ContractException Unsupported(Type type, MethodInfo m, ParameterInfo p)
    {
        return new ContractException(
            $"{type.FullName}.{m.Name}: parameter '{p.Name}' type {p.ParameterType.FullName} is not supported");
    }
}
