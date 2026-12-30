using System.Reflection;
using System.Runtime.ExceptionServices;
using Aix.Alc;

namespace Aix.Cmd.Runtime;

// 命令程序集加载器，用于在执行命令前加载该命令所在的程序集，并按需解析其依赖。
// 返回声明指定命令的程序集。
// 说明：context 为本次执行结束后需要释放的加载上下文，无需释放时为 null。
internal delegate Assembly CommandLoader(CommandInfo command, out AssemblyContext? context);

// 在指定的命令树中匹配命令和动作，加载相应的程序集并执行动作。
internal static partial class CommandRunner
{
    // 按本次调用的参数执行命令，返回动作的退出码。
    // 说明：选定动作后才加载程序集。无论调用成功还是抛出异常，都会释放本次新建的加载上下文。
    internal static async Task<int> Execute(CommandTree tree, CommandContext ctx)
    {
        var load = ctx.TakeLoader();
        var index = 0;
        var cmd = FindCommand(tree, ctx.Args, ref index);
        var action = PickAction(cmd, ctx, ref index);
        AssemblyContext? context = null;
        try
        {
            var assembly = load(cmd, out context);
            return await Invoke(ctx, assembly, (cmd, action, index));
        }
        finally
        {
            context?.Dispose();
        }
    }

    // 从进程当前登记的程序集集合中加载并返回命令程序集。
    // 注意：从默认加载上下文取得的程序集，其模块版本标识必须与登记值一致。其他程序集在本次调用专用的上下文中加载。
    internal static Assembly Load(CommandInfo cmd, out AssemblyContext? context)
    {
        context = null;
        var assemblies = Assemblies.Current;
        var meta = assemblies.Get(cmd.AsmName)
                   ?? throw new Exception($"assembly '{cmd.AsmName}' is not registered");
        if (Defaults.TryLoad(meta.Dll) is { } existing)
        {
            if (existing.ManifestModule.ModuleVersionId != meta.Guid)
                throw new FileLoadException($"Default assembly mismatch: {meta.Dll}");
            return existing;
        }

        context = assemblies.CreateContext(cmd.Path, cmd.AsmName, AssemblySource.FromDefault(typeof(Command).Assembly));
        return context.Require(cmd.AsmName);
    }

    // 创建命令实例，将剩余参数绑定到选定的动作并调用。
    private static Task<int> Invoke(CommandContext ctx, Assembly asm,
        (CommandInfo Command, ActionInfo Action, int Index) selected)
    {
        var (cmd, action, index) = selected;
        var type = asm.GetType(cmd.Classname) ??
                   throw new Exception($"command class '{cmd.Classname}' not found in {asm.Location}");
        var method = ResolveMethod(type, action);
        var instance = CreateInstance(type, ctx);

        // 命令路径和动作名必须出现在参数之前。选定动作后，剩余输入只作为参数处理。
        var tail = ctx.Args.Skip(index);
        var args = action.Raw
            ? [tail.ToArray()]
            : BindArguments(cmd, action, method, tail);
        return Invoke(instance, method, args);
    }

    // 从输入开头匹配命令路径，将索引移到第一个未匹配的参数。
    // 说明：只有根入口在没有参数时才默认执行 help。
    private static CommandInfo FindCommand(CommandTree tree, IReadOnlyList<string> input, ref int index)
    {
        if (!tree.IsRoot && input.Count == 0)
            throw new UsageException("expected a sub command");
        var name = input.Count == 0 ? "help" : input[index++];
        if (IsOption(name)) throw new UsageException($"expected a command before '{name}'");
        // 子树限定了允许执行的命令范围，不能到上级查找同名命令或动作。
        var cmd = tree.Get(name);
        if (cmd is null) throw new UsageException($"unknown command '{name}'");

        while (!cmd.ForwardChildren && index < input.Count)
        {
            var nextWord = input[index];
            // 选项标志着命令路径结束，不能越过它继续找子命令。
            if (IsOption(nextWord)) break;

            var matchingSub = cmd.Children.Get(nextWord);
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

    // 根据命令路径后的输入选择具名动作或默认动作。
    private static ActionInfo PickAction(CommandInfo cmd, CommandContext ctx, ref int index)
    {
        // 命令没有子命令且只有一个默认动作时，后面的词都属于参数，即使与方法名相同。
        if (cmd.IsSole) return cmd.Actions[0];

        var nextWord = index < ctx.Args.Count ? ctx.Args[index] : null;
        if (nextWord is null) return RequireDefaultAction(cmd);
        // 选项属于默认动作，后面的输入不能再改变动作选择。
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

    // 返回命令的默认动作，没有默认动作时报告用法错误。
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
