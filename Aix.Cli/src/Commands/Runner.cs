using System.Globalization;
using System.Reflection;
using System.Runtime.ExceptionServices;

namespace Aix.Cli.Commands;

// 用法错(命令行输入没对上动作的参数表):Aix.Run 统一接住,打成一行错误加提示,退出码 2;
// Command = 出错的命令,接住时顺带把它的用法页打出来,错误信息旁边直接能看到正确用法
public sealed class UsageException(string message, CommandInfo? command = null) : Exception(message)
{
    public CommandInfo? Command { get; } = command;
}

// 执行器:扫描只读元数据,这里才真加载命令 dll、造实例、挑动作、绑参数、调用。
// 从扫描世界带过来的行李只有 CommandInfo 里的 DllPath+TypeName 等字符串
public static class Runner
{
    // actions=命令词之后的裸词(第一个是动作词,剩下的进动作的末参 string[],没有这个口子就是用法错);
    // options=-- 选项,按动作方法的参数名绑定,绑完即弃
    public static async Task<int> Execute(CommandInfo cmd, List<string> actions,
        Dictionary<string, string> options, Context ctx)
    {
        // actions 第一个会被用于挑选 [Command] 模块对应的 [Action] 方法
        // 其他的会作为 [Action] 方法的参数
        var action = PickAction(cmd, actions);

        var rest = actions.Skip(1).ToList();
        if (action.Words is null && rest.Count > 0)
            throw new UsageException($"unexpected argument '{rest[0]}'", cmd);

        var instance = CreateInstance(cmd, ctx);
        var method = ResolveMethod(instance, action);
        var args = BindOptions(cmd, action, method, options, rest);
        return await Invoke(instance, method, args);
    }

    // 根据 CommandInfo 实例 和 actions 列表
    // 挑选出对应的 [Action] 方法
    private static ActionInfo PickAction(CommandInfo cmd, List<string> actions)
    {
        const StringComparison noCase = StringComparison.OrdinalIgnoreCase;
        // 如果命令行传入了 action 参数: 遍历 cmd.Actions 查找 Name == actions[0] 的命令;
        // 带子命令的节点,这个词既可能是敲错的子命令也可能是敲错的动作,两边都提
        if (actions.Count > 0)
            return cmd.Actions.FirstOrDefault(a => string.Equals(a.Name, actions[0], noCase))
                   ?? throw new UsageException(
                       cmd.Subs.Count > 0
                           ? $"unknown sub command or action '{actions[0]}' for command '{cmd.Path}'"
                           : $"unknown action '{actions[0]}' for command '{cmd.Path}'", cmd);

        // 否则，遍历 cmd.Actions 选择 [Action(true)] 的命令
        return cmd.Actions.FirstOrDefault(a => a.Default)
               ?? throw new UsageException(
                   cmd.Subs.Count > 0
                       ? $"command '{cmd.Path}' requires a sub command or an action"
                       : $"command '{cmd.Path}' requires an action", cmd);
    }

    // 命令 dll 现在装进默认 ALC;它的依赖在别的子目录时,由 Aix.Main 挂的钩子按文件名找。
    // Context 经构造函数进基类;命令类契约见扫描侧 ValidateContract
    private static Command CreateInstance(CommandInfo cmd, Context ctx)
    {
        var asm = Assembly.LoadFrom(cmd.Dll);
        var type = asm.GetType(cmd.TypeName)
                   ?? throw new InvalidOperationException(
                       $"type '{cmd.TypeName}' not found in {cmd.Dll}");
        return Activator.CreateInstance(type, ctx) as Command
               ?? throw new InvalidOperationException($"'{cmd.TypeName}' is not a Command");
    }

    // 扫描侧只记了方法名,执行侧拿实例的真类型换回可调用的 MethodInfo(仍按忽略大小写匹配)
    private static MethodInfo ResolveMethod(Command instance, ActionInfo action)
    {
        return instance.GetType().GetMethods()
                   .FirstOrDefault(m =>
                       string.Equals(m.Name, action.Name, StringComparison.OrdinalIgnoreCase))
               ?? throw new InvalidOperationException(
                   $"action method '{action.Name}' not found on '{instance.GetType().FullName}'");
    }

    // 绑参数:命令行给了就转换,没给看参数默认值,都没就是缺必填选项;
    // 选项表里没被任何参数认领的键是敲错了,当场报出来
    private static object?[] BindOptions(CommandInfo cmd, ActionInfo action, MethodInfo method,
        Dictionary<string, string> options, List<string> words)
    {
        var parameters = method.GetParameters();
        var args = new object?[parameters.Length];
        var bound = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < parameters.Length; i++)
        {
            var p = parameters[i];
            // 末参 string[] 收剩余裸词(经扫描侧的 Words 认定,不走选项绑定):
            // 一个裸词没有也是空数组,声明在它身上的默认值永远用不到
            if (p.ParameterType == typeof(string[]))
            {
                args[i] = words.ToArray();
                continue;
            }

            if (options.TryGetValue(p.Name!, out var raw))
            {
                bound.Add(p.Name!);
                args[i] = Convert(cmd, p, raw);
            }
            else if (p.HasDefaultValue)
            {
                args[i] = p.DefaultValue;
            }
            else
            {
                throw new UsageException(
                    $"missing required option --{p.Name} for '{cmd.Path} {action.Name}'", cmd);
            }
        }

        foreach (var key in options.Keys.Where(key => !bound.Contains(key)))
            throw new UsageException($"unknown option --{key} for '{cmd.Path} {action.Name}'", cmd);
        return args;
    }

    // 调用并收退出码:动作声明的是 int 或 Task<int>(扫描侧已校验),异步动作在这里等完
    private static async Task<int> Invoke(Command instance, MethodInfo method, object?[] args)
    {
        object? result;
        try
        {
            result = method.Invoke(instance, args);
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            // 反射调用会把动作抛的异常裹进 TargetInvocationException,这里拆掉包装还原原异常,
            // 堆栈也用 ExceptionDispatchInfo 接回——上层(Aix.Run)看到的就是动作自己的异常
            ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw; // 不会执行到
        }

        return result switch
        {
            Task<int> t => await t,
            int code => code,
            _ => throw new InvalidOperationException(
                $"action '{method.Name}' must return int or Task<int>")
        };
    }

    // 按参数类型转换;数字用不变文化解析,不跟系统区域走。转不动 = 用法错
    private static object Convert(CommandInfo cmd, ParameterInfo p, string raw)
    {
        if (p.ParameterType == typeof(string)) return raw;
        // 枚举按名字绑,大小写不敏感(与命令/动作/选项同一口径);敲错时把合法值报出来
        if (p.ParameterType.IsEnum)
        {
            try
            {
                return Enum.Parse(p.ParameterType, raw, true);
            }
            // 名字对不上/空串 = ArgumentException;数字值超出底子类型范围 = OverflowException
            // (Enum.Parse 不抛 FormatException)——都是敲错值,按用法错报合法值
            catch (Exception e) when (e is ArgumentException or OverflowException)
            {
                throw new UsageException(
                    $"invalid value '{raw}' for option --{p.Name} (expected: {string.Join("|", Enum.GetNames(p.ParameterType))})",
                    cmd);
            }
        }

        if (p.ParameterType == typeof(int)
            && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i)) return i;
        if (p.ParameterType == typeof(long)
            && long.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var l)) return l;
        if (p.ParameterType == typeof(float)
            && float.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var f)) return f;
        if (p.ParameterType == typeof(double)
            && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
        if (p.ParameterType == typeof(bool) && bool.TryParse(raw, out var b)) return b;
        throw new UsageException($"invalid value '{raw}' for option --{p.Name}", cmd);
    }
}
