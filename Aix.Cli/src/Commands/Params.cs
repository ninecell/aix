using System.Globalization;
using System.Reflection;

namespace Aix.Cli.Commands;

// 方法参数信息:Name=参数名(即选项名),Type=类型名(string/int/long/float/double/bool,bool 即开关,
// 不带值;枚举直接列合法值如 Debug|Release),Desc 来自 [Desc],
// Required=没有默认值即必填,Default=默认值的字符串形式("" = 默认为 null 或空串)。
// 只装字符串:MetadataLoadContext 的类型对象出不了扫描这扇门
public sealed record ArgInfo(string Name, string Desc, string Type, bool Required, string Default);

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
    // 末参 string[] 是例外:它不是选项,是"动作词之后剩余裸词"的兜着口,记到 out words 上
    internal static List<ArgInfo> Resolve(Type type, MethodInfo m, out (string Name, string Desc)? words)
    {
        var args = new List<ArgInfo>();
        words = null;
        var ps = m.GetParameters();
        for (var i = 0; i < ps.Length; i++)
        {
            var p = ps[i];
            var desc = GetDesc(p);

            if (p.ParameterType.FullName == "System.String[]")
            {
                // 只许放末位(params 天然末位):后面还有参数就没法说清裸词到哪截止
                if (i != ps.Length - 1)
                    throw new Exception(
                        $"{type.FullName}.{m.Name}: string[] parameter '{p.Name}' must be the last parameter");
                words = (p.Name!, desc);
                continue;
            }

            // 必填=没有默认值
            var required = !p.HasDefaultValue;
            var def = GetDefault(p);
            args.Add(new ArgInfo(p.Name!, desc, GetDisplayName(type, m, p), required, def));
        }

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
    // 都不认得 = 扫描错。FullName 为 null(开放泛型参数 T)落不进任何展示名,一并走扫描错
    private static string GetDisplayName(Type type, MethodInfo m, ParameterInfo p)
    {
        var typeName = p.ParameterType.FullName;
        if (typeName is not null && Mapping.TryGetValue(typeName, out var alias)) return alias;
        if (p.ParameterType.IsEnum) return string.Join("|", p.ParameterType.GetEnumNames());

        throw new Exception(
            $"{type.FullName}.{m.Name}: parameter '{p.Name}' type {p.ParameterType.FullName} is not supported");
    }
}
