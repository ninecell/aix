using System.Globalization;
using System.Reflection;
using global::Aix.Cmd;

namespace Aix.Cli.Runtime;

// 方法参数信息:Name=参数名(即选项名),Type=类型名(string/int/long/float/double/bool,bool 即开关,
// 不带值;枚举直接列合法值如 Debug|Release;数组是"元素名[]",值走重复键),Desc 来自 [Desc],
// Required=没有默认值即必填,Default=默认值的字符串形式("" = 默认为 null 或空串)。
// 只装字符串:MetadataLoadContext 的类型对象出不了扫描这扇门
internal sealed record ArgInfo(
    string Name,
    string Desc,
    string Type,
    bool Required,
    string Default,
    // 数组参数:同键可重复给值(--k=a --k=b),用法页标 repeatable
    bool Repeatable = false);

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

    // 选项=动作方法的参数:名字/类型来自参数声明,Desc 来自 [Desc],默认值/必填由参数本身表达。
    // 数组与标量同规:也是一个选项,值走重复键;没有"缺一个值"的形态,没给就是空数组,天然可选
    internal static List<ArgInfo> Resolve(Type type, MethodInfo m)
    {
        var args = (from p in m.GetParameters()
                let isArray = p.ParameterType.IsArray
                let required = !p.HasDefaultValue && !isArray
                let desc = GetDesc(p)
                let alias = GetDisplayName(type, m, p)
                let def = GetDefault(p)
                select new ArgInfo(p.Name!, desc, alias, required, def, isArray))
            .ToList();

        // 同名参数(仅大小写不同)报错:参数名是 --key,选项袋大小写不敏感,x 与 X 会抢同一个键
        var seen = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in args)
            if (!seen.TryAdd(a.Name, a.Name))
                throw new ContractException(
                    $"{type.FullName}.{m.Name}: duplicate parameter '{seen[a.Name]}' and '{a.Name}'");

        // 参数按名字排好:将来无论谁显示,顺序都是定的
        args.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
        return args;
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
