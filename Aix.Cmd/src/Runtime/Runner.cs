using System.Reflection;
using System.Runtime.ExceptionServices;

namespace Aix.Cmd.Runtime;

// 根据命令行输入选择并执行动作。
// 说明：命令表不保存类型或程序集对象，选定动作后才解析对应的程序集和方法。
internal static partial class CommandRunner
{
    private const StringComparison NoCase = StringComparison.OrdinalIgnoreCase;
    // 没有输入命令时默认执行的帮助命令。
    private const string HelpCommand = "help";

    // 从根命令或指定父命令的子命令中选择动作，执行并返回退出码。
    internal static async Task<int> Execute(CommandContext ctx, Func<CommandInfo, Assembly> resolve,
        CommandInfo? parent = null)
    {
        var index = 0;
        var cmd = FindCommand(ctx, parent, ref index);
        var action = PickAction(cmd, ctx, ref index);

        var asm = resolve(cmd);
        var type = asm.GetType(cmd.Classname) ??
                   throw new Exception($"command class '{cmd.Classname}' not found in {asm.Location}");
        var method = ResolveMethod(type, action);
        var instance = CreateInstance(type, ctx);

        // 命令路径和动作名必须出现在参数之前。选定动作后，剩余输入只作为参数处理。
        var tail = ctx.Args.Skip(index);
        var args = action.Raw
            ? [tail.ToArray()]
            : BindArguments(cmd, action, method, tail);
        return await Invoke(instance, method, args);
    }

    // 从输入开头匹配命令路径，将索引移到第一个未匹配的参数。
    // 说明：未指定父命令且输入为空时默认执行 help。
    private static CommandInfo FindCommand(CommandContext ctx, CommandInfo? parent, ref int index)
    {
        var input = ctx.Args;
        if (parent is not null && input.Count == 0)
            throw new UsageException($"expected a sub command of '{parent.Path}'");
        var name = input.Count == 0 ? HelpCommand : input[index++];
        if (IsOption(name)) throw new UsageException($"expected a command before '{name}'");
        // 指定父命令时只从它的下一层查找，不能退回根命令表。
        var cmd = parent is null ? ctx.Commands.GetValueOrDefault(name) : FindChild(parent, name);
        if (cmd is null) throw new UsageException($"unknown command '{name}'");

        while (!cmd.ForwardChildren && index < input.Count)
        {
            var nextWord = input[index];
            // 选项标志着命令路径结束，不能越过它继续找子命令。
            if (IsOption(nextWord)) break;

            var matchingSub = FindChild(cmd, nextWord);
            // 未匹配的名称可能是动作名，需留给后续的动作查找。
            if (matchingSub is null) break;

            cmd = matchingSub;
            index++;
        }

        if (cmd.Actions.Count != 0) return cmd;
        var message = index == input.Count || IsOption(input[index])
            ? $"command '{cmd.Path}' requires a sub command"
            : $"unknown sub command '{input[index]}' for command '{cmd.Path}'";
        throw new CommandUsageException(message, cmd);
    }

    // 按名称查找直接子命令，不区分大小写。
    private static CommandInfo? FindChild(CommandInfo cmd, string name)
    {
        return cmd.Children.FirstOrDefault(sub => string.Equals(sub.Name, name, NoCase));
    }

    // 根据命令路径后的输入选择具名动作或默认动作。
    private static ActionInfo PickAction(CommandInfo cmd, CommandContext ctx, ref int index)
    {
        // 命令没有子命令且只有一个默认动作时，后面的词都属于参数，即使与方法名相同。
        if (cmd.IsSole) return cmd.Actions[0];

        var nextWord = index < ctx.Args.Count ? ctx.Args[index] : null;
        if (nextWord is null) return RequireDefaultAction(cmd);
        // 遇到选项后不再查找动作名。
        if (IsOption(nextWord)) return RequireDefaultAction(cmd);

        // 启用子命令转发时，本命令的具名动作仍优先于转发。
        if (cmd.FindNamedAction(nextWord) is { } action)
        {
            index++;
            return action;
        }

        if (cmd.ForwardChildren) return RequireDefaultAction(cmd);
        var message = cmd.Children.Count == 0
            ? $"unknown action '{nextWord}' for command '{cmd.Path}'"
            : $"unknown sub command or action '{nextWord}' for command '{cmd.Path}'";
        throw new CommandUsageException(message, cmd);
    }

    // 返回命令的默认动作，缺少默认动作时提示应指定的名称。
    private static ActionInfo RequireDefaultAction(CommandInfo cmd)
    {
        var action = cmd.Actions.FirstOrDefault(a => a.Default);
        if (action is not null) return action;

        var message = cmd.Children.Count == 0
            ? $"command '{cmd.Path}' requires an action"
            : $"command '{cmd.Path}' requires a sub command or an action";
        throw new CommandUsageException(message, cmd);
    }

    // 判断输入是否以两个短横线开头，作为命令行选项处理。
    private static bool IsOption(string word)
    {
        return word.StartsWith("--", StringComparison.Ordinal);
    }

    // 用本次调用的上下文创建命令实例。
    private static Command CreateInstance(Type type, CommandContext ctx)
    {
        var ctor = type.GetConstructor(BindingFlags.Public | BindingFlags.Instance | BindingFlags.ExactBinding,
            null, [typeof(CommandContext)], null) ?? throw new MissingMethodException(type.FullName, ".ctor(Context)");
        return (Command)Unwrap(() => ctor.Invoke([ctx]));
    }

    // 在命令类中查找与动作声明对应的方法。
    // 说明：按方法名的原始拼写匹配，用默认标记区分同名的默认动作和具名动作。
    private static MethodInfo ResolveMethod(Type type, ActionInfo action)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (var method in type.GetMethods(flags))
        {
            if (method.Name != action.Name) continue;
            var attr = method.GetCustomAttribute<ActionAttribute>(false);
            if (attr is null || attr.Default != action.Default) continue;
            return method;
        }

        throw new Exception($"action method '{action.Name}' not found on '{type.FullName}'");
    }

    // 调用同步或异步动作并返回退出码。
    private static async Task<int> Invoke(Command instance, MethodInfo method, object?[] args)
    {
        var result = Unwrap(() => method.Invoke(instance, args));

        return result switch
        {
            Task<int> t => await t,
            int code => code,
            _ => throw new Exception(
                $"action '{method.Name}' must return int or Task<int>")
        };
    }

    // 执行反射调用，发生异常时重新抛出原始异常并保留调用堆栈。
    private static T Unwrap<T>(Func<T> call)
    {
        try
        {
            return call();
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw; // 上一行总会抛出原异常，此处只为满足返回路径检查。
        }
    }
}
