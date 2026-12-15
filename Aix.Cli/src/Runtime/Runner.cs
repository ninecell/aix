using System.Reflection;
using System.Runtime.ExceptionServices;
using Aix.Alc;
using Aix.Cmd;

namespace Aix.Cli.Runtime;

// 执行器按命令行顺序选定命令和动作，再加载程序集、构造实例、绑定参数并调用。
// 扫描侧交过来的只有 CommandInfo 里的 AsmName、Classname 等字符串,不带扫描时的 Type/Assembly 对象
internal static partial class Runner
{
    private const StringComparison NoCase = StringComparison.OrdinalIgnoreCase;
    private const string HelpCommand = "help";

    // 路径必须是连续的前缀；选定动作以后再也不拿输入去查子命令或动作名。
    internal static async Task<int> Execute(Context ctx)
    {
        var index = 0;
        var cmd = FindCommand(ctx, ref index);
        var action = PickAction(cmd, ctx, ref index);

        var instance = CreateInstance(cmd, ctx);
        var method = ResolveMethod(instance, action);

        // aix <command|...> [action|...] [option|...]
        // option: 是目标方法的参数，所以应该有序的出现在 [action] 之后
        var tail = ctx.Args.Skip(index);
        var args = action.Raw
            ? [tail.ToArray()]
            : BindArguments(cmd, action, method, tail);
        return await Invoke(instance, method, args);
    }

    // 从命令行输入的一堆参数中，查找 [Command]
    // 如: aix server start --name=game
    private static CommandInfo FindCommand(Context ctx, ref int index)
    {
        var input = ctx.Args;
        // 如果没有任何输入，则默认调用 help 命令，即:
        // 输入 aix -> help.cs
        var name = input.Count == 0 ? HelpCommand : input[index++];
        if (IsOption(name)) throw new UsageException($"expected a command before '{name}'");
        if (!ctx.Commands.TryGetValue(name, out var cmd))
            throw new UsageException($"unknown command '{name}'");

        while (index < input.Count)
        {
            var nextWord = input[index];
            // 选项标志着命令路径结束，不能越过它继续找子命令。
            if (IsOption(nextWord)) break;

            var subCommands = cmd.Children;
            if (subCommands.Count == 0) break;

            var matchingSub = subCommands.FirstOrDefault(sub => string.Equals(sub.Name, nextWord, NoCase));
            // 没匹配到的词可能是动作名；只有确认它是子命令才消耗它。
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

    // index 指向命令路径之后第一个尚未消费的词。只有显式动作名会推进它。
    private static ActionInfo PickAction(CommandInfo cmd, Context ctx, ref int index)
    {
        // 命令本身已经唯一确定默认动作；后面的词全是输入，即使恰好与方法同名。
        if (cmd.IsSole) return cmd.Actions[0];

        var nextWord = index < ctx.Args.Count ? ctx.Args[index] : null;
        if (nextWord is null) return RequireDefaultAction(cmd);
        // 选项标志着参数已经开始，留给绑定器，不从后面再找动作词。
        if (IsOption(nextWord)) return RequireDefaultAction(cmd);

        // 有裸词就是在点名动作；名字不对要报错，不能退回默认动作。
        var action = RequireNamedAction(cmd, nextWord);
        index++;
        return action;
    }

    private static ActionInfo RequireDefaultAction(CommandInfo cmd)
    {
        var action = cmd.Actions.FirstOrDefault(a => a.Default);
        if (action is not null) return action;

        var message = cmd.Children.Count == 0
            ? $"command '{cmd.Path}' requires an action"
            : $"command '{cmd.Path}' requires a sub command or an action";
        throw new CommandUsageException(message, cmd);
    }

    private static ActionInfo RequireNamedAction(CommandInfo cmd, string word)
    {
        var action = cmd.FindNamedAction(word);
        if (action is not null) return action;

        var message = cmd.Children.Count == 0
            ? $"unknown action '{word}' for command '{cmd.Path}'"
            : $"unknown sub command or action '{word}' for command '{cmd.Path}'";
        throw new CommandUsageException(message, cmd);
    }

    private static bool IsOption(string word)
    {
        return word.StartsWith("--", StringComparison.Ordinal);
    }

    private static Assembly ResolveAssembly(CommandInfo cmd)
    {
        // 自加载阶段直接读取这份程序集；构建前不依赖部署扫描的名册。
        var own = typeof(Aix).Assembly;
        if (string.Equals(cmd.AsmName, own.GetName().Name, NoCase)) return own;

        var meta = Metadata.Get(cmd.AsmName)
                   ?? throw new Exception($"command '{cmd.Path}' assembly not found: {cmd.AsmName}");
        return Assemblies.Require(meta.Dll);
    }

    private static Command CreateInstance(CommandInfo cmd, Context ctx)
    {
        var asm = ResolveAssembly(cmd);
        var type = asm.GetType(cmd.Classname) ??
                   throw new Exception($"command class '{cmd.Classname}' not found in {asm.Location}");
        var ctor = type.GetConstructor(BindingFlags.Public | BindingFlags.Instance | BindingFlags.ExactBinding,
            null, [typeof(Context)], null) ?? throw new MissingMethodException(type.FullName, ".ctor(Context)");
        return (Command)Unwrap(() => ctor.Invoke([ctx]));
    }

    // 名字来自同一份程序集，按原拼写匹配；同名的两个动作靠 [Action] 的默认标记区分。
    private static MethodInfo ResolveMethod(Command instance, ActionInfo action)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        return instance.GetType()
                   .GetMethods(flags)
                   .FirstOrDefault(m =>
                       m.Name == action.Name
                       && m.GetCustomAttribute<ActionAttribute>(false)?.Default == action.Default)
               ?? throw new Exception(
                   $"action method '{action.Name}' not found on '{instance.GetType().FullName}'");
    }

    // 调用并收退出码:动作声明的是 int 或 Task<int>(扫描侧已校验),异步动作在这里等完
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

    // 反射调用(造实例/调动作)会把业务代码抛的异常裹进 TargetInvocationException,
    // 这里拆掉包装还原原异常,堆栈也用 ExceptionDispatchInfo 接回——
    // 上层(Aix.Run)看到的就是业务自己的异常
    private static T Unwrap<T>(Func<T> call)
    {
        try
        {
            return call();
        }
        catch (TargetInvocationException e) when (e.InnerException is not null)
        {
            ExceptionDispatchInfo.Capture(e.InnerException).Throw();
            throw; // 不会执行到
        }
    }
}
