using System.Globalization;
using System.Reflection;

namespace Aix.Cmd.Runtime;

internal static partial class CommandRunner
{
    // 将命令行选项绑定为动作实参，必要时构造选项对象。
    private static object?[] BindArguments(CommandInfo cmd, ActionInfo action, MethodInfo method,
        IEnumerable<string> tail)
    {
        var options = ParseOptions(cmd, tail);
        var ctor = Params.OptionsConstructor(method, CommandTypes.Runtime);
        var parameters = ctor is null ? method.GetParameters() : ctor.GetParameters();
        var values = BindParameters(cmd, action, parameters, options);

        // 所有输入通过校验后才调用选项构造函数，避免无效输入触发构造逻辑。
        return ctor is null ? values : [Unwrap(() => ctor.Invoke(values))];
    }

    // 按参数声明顺序转换选项值，检查缺少的必填项和未知选项。
    // 说明：省略选项时优先使用参数默认值，没有默认值的数组使用空数组。
    private static object?[] BindParameters(CommandInfo cmd, ActionInfo action, ParameterInfo[] parameters,
        Dictionary<string, List<string>> options)
    {
        var args = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var p = parameters[i];
            if (p.Name is { } name && options.Remove(name, out var values))
                args[i] = Convert(cmd, p, values);
            else if (p.HasDefaultValue)
                args[i] = p.DefaultValue;
            else if (p.ParameterType.IsArray)
                // 已确认参数是数组，因此一定能取得元素类型。
                args[i] = Array.CreateInstance(p.ParameterType.GetElementType()!, 0);
            else
                throw new CommandUsageException(
                    $"missing required option --{Params.OptionName(p)} for '{Scope(cmd, action)}'", cmd);
        }

        if (options.Count != 0)
            throw new CommandUsageException($"unknown option --{options.Keys.First()} for '{Scope(cmd, action)}'", cmd);
        return args;
    }

    // 按选项名收集输入值，忽略名称的大小写，保留各值的输入顺序。
    // 说明：每项必须以 -- 开头，只按第一个等号分隔名称和值。没有等号时按字符串 "true" 处理。
    private static Dictionary<string, List<string>> ParseOptions(CommandInfo cmd, IEnumerable<string> tail)
    {
        const string prefix = "--";
        var options = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var arg in tail)
        {
            if (!arg.StartsWith(prefix, StringComparison.Ordinal))
                throw new CommandUsageException($"unexpected argument '{arg}'", cmd);

            var pos = arg.IndexOf('=');
            var key = pos < 0 ? arg[prefix.Length..] : arg[prefix.Length..pos];
            if (!options.TryGetValue(key, out var values))
                options.Add(key, values = []);
            values.Add(pos < 0 ? "true" : arg[(pos + 1)..]);
        }

        return options;
    }

    // 生成错误信息中用于定位动作的命令路径。
    // 说明：默认动作或唯一动作不需要附加动作名。
    private static string Scope(CommandInfo cmd, ActionInfo action)
    {
        return action.Default || cmd.Actions.Count == 1 ? cmd.Path : $"{cmd.Path} {action.Name}";
    }

    // 将同一选项的输入值转换为参数要求的标量或数组。
    // 注意：标量不能重复指定。数组按输入顺序逐个转换，不按分隔符拆分。
    private static object Convert(CommandInfo cmd, ParameterInfo p, IReadOnlyList<string> values)
    {
        var t = p.ParameterType;
        if (t.IsArray && t.GetElementType() is { } elem)
        {
            var arr = Array.CreateInstance(elem, values.Count);
            for (var i = 0; i < values.Count; i++)
                arr.SetValue(ConvertScalar(cmd, p, elem, values[i]), i);
            return arr;
        }

        if (values.Count > 1)
            throw new CommandUsageException($"option --{Params.OptionName(p)} given multiple times", cmd);
        return ConvertScalar(cmd, p, t, values[0]);
    }

    // 将单个输入值转换为指定类型，转换失败时报告用法错误。
    // 说明：数字格式不受系统区域设置影响。
    private static object ConvertScalar(CommandInfo cmd, ParameterInfo p, Type t, string raw)
    {
        if (t == typeof(string)) return raw;
        // Enum.Parse 也接受数字和逗号分隔的组合，但命令行只允许单个枚举名称，不区分大小写。
        if (t.IsEnum)
        {
            var names = Enum.GetNames(t);
            var hit = names.FirstOrDefault(n => string.Equals(n, raw, StringComparison.OrdinalIgnoreCase));
            if (hit is null)
                throw new CommandUsageException(
                    $"invalid value '{raw}' for option --{Params.OptionName(p)} (expected: {string.Join("|", names)})",
                    cmd);
            return Enum.Parse(t, hit);
        }

        if (t == typeof(int)
            && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return i;
        if (t == typeof(long)
            && long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l)) return l;
        if (t == typeof(float)
            && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) return f;
        if (t == typeof(double)
            && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
        if (t == typeof(bool) && bool.TryParse(raw, out var b)) return b;
        throw new CommandUsageException($"invalid value '{raw}' for option --{Params.OptionName(p)}", cmd);
    }
}
