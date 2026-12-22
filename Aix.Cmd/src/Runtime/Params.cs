using System.Globalization;
using System.Reflection;

namespace Aix.Cmd.Runtime;

// [Action] 方法的解析模块:参数表(Resolve)与返回形状(IsIntOrTaskInt)都在这
internal static class Params
{
    // 参数类型(CLR 全名) → 用法页 Type 一栏的展示名
    private static readonly Dictionary<string, string> Mapping = new()
    {
        ["System.String"] = "string",
        ["System.Int32"] = "int",
        ["System.Int64"] = "long",
        ["System.Single"] = "float",
        ["System.Double"] = "double",
        ["System.Boolean"] = "bool"
    };

    // 只读元数据,不构造注解或选项对象。扫描与执行用同一规则选构造函数。
    internal static ConstructorInfo? OptionsConstructor(MethodInfo method)
    {
        var parameters = method.GetParameters();
        var p = Array.Find(parameters, p => HasOptions(p.ParameterType));
        if (p is null) return null;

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

    // 即使只问 HasDefaultValue,运行时也可能执行 CustomConstantAttribute.Value;MLC 不会。
    private static void RejectCustomConstant(ParameterInfo p, string scope)
    {
        foreach (var attr in p.GetCustomAttributesData())
            for (var t = attr.AttributeType; t is not null; t = t.BaseType)
                if (t.FullName == typeof(System.Runtime.CompilerServices.CustomConstantAttribute).FullName)
                    throw new ContractException(
                        $"{scope}: parameter '{p.Name}' must not use a custom constant default");
    }

    private static bool HasOptions(Type t)
    {
        // ref/in/out T 的注解在 T 上,但不能把 T& 当 T 绑定。
        if (t.IsByRef) t = t.GetElementType()!;
        if (t.HasElementType || t.IsGenericParameter || t.IsFunctionPointer || t.IsEnum ||
            (t.FullName is { } name && Mapping.ContainsKey(name))) return false;
        return t.GetCustomAttributesData().Any(a => a.AttributeType.FullName == typeof(OptionsAttribute).FullName);
    }

    // 选项来自标记类型的构造参数或动作方法的平铺参数;默认值/必填由参数本身表达。
    // 数组与标量同规:也是一个选项,值走重复键;没有"缺一个值"的形态,没给就是空数组,天然可选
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

        // 参数按名字排好:将来无论谁显示,顺序都是定的
        args.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return args;
    }

    // 参数必须有名字:命令行的键就是参数名,没名字的参数给不出选项。
    // 同名参数(仅大小写不同)也报错:选项表不分大小写,x 与 X 会抢同一个键。
    // 重名报的是参数的原写法:选项名首字母已转小写,拿选项名报就成了 'x' and 'x'
    private static void CheckNames(Type type, MethodInfo m, ParameterInfo[] parameters)
    {
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < parameters.Length; i++)
        {
            var p = parameters[i];
            // 没名字就印不出名字,只能报它是第几个参数
            if (string.IsNullOrEmpty(p.Name))
                throw new ContractException($"{type.FullName}.{m.Name}: action parameter #{i + 1} must be named");
            if (!seen.TryAdd(p.Name, p.Name))
                throw new ContractException(
                    $"{type.FullName}.{m.Name}: duplicate parameter '{seen[p.Name]}' and '{p.Name}'");
        }
    }

    // 选项名 = 参数名,首字母大写的转成小写:参数名按 C# 命名走(record 括号里的参数就是属性,大写开头),
    // 命令行选项统一小写开头。执行时按参数名不分大小写认键,所以这里只管印出来的写法(扫描结果、帮助页、报错)
    internal static string OptionName(ParameterInfo p)
    {
        // 扫描时 CheckNames 已查过:走到这里的参数都有名字
        var name = p.Name!;
        return char.IsUpper(name[0]) ? char.ToLowerInvariant(name[0]) + name[1..] : name;
    }

    // 参数描述:读参数上的 [Desc] 注解,没挂就是空串
    private static string GetDesc(ParameterInfo p)
    {
        var attr = p.GetCustomAttributesData()
            .FirstOrDefault(a => a.AttributeType.FullName == typeof(DescAttribute).FullName);
        return attr is null ? "" : (string)attr.ConstructorArguments[0].Value!;
    }

    // 默认值的字符串形式,给用法页看:bool 给 true/false,枚举换回名字,其余 InvariantCulture 转字符串。
    // MLC 下只能读 RawDefaultValue,DefaultValue 会直接抛;没有默认值/默认值为 null 都给 ""
    private static string GetDefault(ParameterInfo p)
    {
        // 数组没有默认值一栏(显式 = null 除外,那种执行器照参数默认值绑 null):没给就是空数组
        if (p.ParameterType.IsArray) return "";
        if (!p.HasDefaultValue || p.RawDefaultValue is not { } v) return "";
        return v switch
        {
            bool b => b ? "true" : "false",
            // 枚举常量在 MLC 下按底子类型给值,换回名字给用法页看;
            // flags 组合/未命名值换不回名字,退回数字
            _ when p.ParameterType.IsEnum =>
                p.ParameterType.GetEnumName(v) ?? Convert.ToString(v, CultureInfo.InvariantCulture) ?? "",
            _ => Convert.ToString(v, CultureInfo.InvariantCulture) ?? ""
        };
    }

    // 返回形状只认 int 与 Task<int>(退出码);metadata 世界没有 typeof 可比,仍按全名字符串
    internal static bool IsIntOrTaskInt(Type t)
    {
        return t.FullName == "System.Int32"
               || (t.IsGenericType
                   && t.GetGenericTypeDefinition().FullName == "System.Threading.Tasks.Task`1"
                   && t.GetGenericArguments()[0].FullName == "System.Int32");
    }

    // 参数的 Type 一栏:CLR 全名换展示名(string/int/...),枚举直接列合法值(值的敲入大小写不敏感);
    // 数组是"元素展示名[]"。都不认得 = 扫描错。FullName 为 null(开放泛型参数 T)落不进任何展示名,
    // 一并走扫描错
    private static string GetDisplayName(Type type, MethodInfo m, ParameterInfo p)
    {
        var t = p.ParameterType;
        if (!t.IsArray) return ElementName(t) ?? throw Unsupported(type, m, p);

        // 数组只认一维且元素可展示:多维/交错(元素还是数组)没有对应的命令行形态,走扫描错
        return t.GetArrayRank() == 1 && t.GetElementType() is { } elem && ElementName(elem) is { } shown
            ? shown + "[]"
            : throw Unsupported(type, m, p);
    }

    // 标量或数组元素的展示名;不认得给 null
    private static string? ElementName(Type t)
    {
        var typeName = t.FullName;
        if (typeName is not null && Mapping.TryGetValue(typeName, out var alias)) return alias;
        if (t.IsEnum) return string.Join("|", t.GetEnumNames());
        return null;
    }

    // 报错报参数自己的类型:交错数组(int[][])的元素是数组,报元素类型会让人以为那个一维数组不认
    private static ContractException Unsupported(Type type, MethodInfo m, ParameterInfo p)
    {
        return new ContractException(
            $"{type.FullName}.{m.Name}: parameter '{p.Name}' type {p.ParameterType.FullName} is not supported");
    }
}
