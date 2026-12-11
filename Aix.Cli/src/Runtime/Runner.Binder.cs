using System.Globalization;
using System.Reflection;
using Aix.Cmd;

namespace Aix.Cli.Runtime;

internal static partial class Runner
{
    // 绑参数:命令行给了就转换(数组=重复键逐个转换),没给看参数默认值,数组没给是空数组,
    // 都没就是缺必填选项;选项表里没被任何参数认领的键是敲错了,当场报出来
    private static object?[] BindArguments(CommandInfo cmd, ActionInfo action, MethodInfo method, IEnumerable<string> tail)
    {
        var options = ParseOptions(cmd, tail);
        var ctor = Params.OptionsConstructor(method);
        var parameters = ctor is null ? method.GetParameters() : ctor.GetParameters();
        var values = BindParameters(cmd, action, parameters, options);

        // 输入全部校验通过后才执行业务构造函数。帮助页只读取它的参数声明。
        return ctor is null ? values : [Unwrap(() => ctor.Invoke(values))];
    }

    private static object?[] BindParameters(CommandInfo cmd, ActionInfo action, ParameterInfo[] parameters,
        Dictionary<string, List<string>> options)
    {
        var args = new object?[parameters.Length];
        for (var i = 0; i < parameters.Length; i++)
        {
            var p = parameters[i];
            if (p.Name is { } name && options.Remove(name, out var values))
            {
                args[i] = Convert(cmd, p, values);
            }
            else if (p.HasDefaultValue)
            {
                args[i] = p.DefaultValue;
            }
            else if (p.ParameterType.IsArray)
            {
                // 数组没给 = 空数组:值都在重复键里,没有"缺一个值"的形态
                args[i] = Array.CreateInstance(p.ParameterType.GetElementType()!, 0);
            }
            else
            {
                throw new CommandUsageException(
                    $"missing required option --{Params.OptionName(p)} for '{Scope(cmd, action)}'", cmd);
            }
        }

        if (options.Count != 0)
            throw new CommandUsageException($"unknown option --{options.Keys.First()} for '{Scope(cmd, action)}'", cmd);
        return args;
    }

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

    // 默认动作的调用路径就是命令路径；单动作命令也不需要用动作名消歧。
    private static string Scope(CommandInfo cmd, ActionInfo action)
    {
        return action.Default || cmd.Actions.Count == 1 ? cmd.Path : $"{cmd.Path} {action.Name}";
    }

    // 按参数类型转换;数字用不变文化解析,不跟系统区域走。转不动 = 用法错。
    // 数组:重复键逐个转换再装袋(元素走同一套标量规则),不做任何分隔符拆分;
    // 标量给多次 = 敲多了,按用法错报(不静默取最后一个)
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

    private static object ConvertScalar(CommandInfo cmd, ParameterInfo p, Type t, string raw)
    {
        if (t == typeof(string)) return raw;
        // 枚举只按名字绑,大小写不敏感(与命令/动作/选项同一口径)。数字值与逗号组合
        // (Enum.Parse 都吃)没有命令行形态,一律按敲错值报出合法值
        if (t.IsEnum)
        {
            var names = Enum.GetNames(t);
            var hit = names.FirstOrDefault(n => string.Equals(n, raw, StringComparison.OrdinalIgnoreCase));
            if (hit is null)
                throw new CommandUsageException(
                    $"invalid value '{raw}' for option --{Params.OptionName(p)} (expected: {string.Join("|", names)})", cmd);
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
