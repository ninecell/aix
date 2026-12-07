using System.Reflection;
using System.Runtime.ExceptionServices;
using Aix.Alc;
using Aix.Cmd;

namespace Aix.Cli.Runtime;

// 执行器:扫描只读元数据,这里才逐词下钻找到命令、真加载命令 dll、造实例、挑动作、绑参数、调用。
// 扫描侧交过来的只有 CommandInfo 里的 AsmName、Classname 等字符串,不带扫描时的 Type/Assembly 对象
internal static partial class Runner
{
    private const StringComparison NoCase = StringComparison.OrdinalIgnoreCase;
    private const string HelpCommand = "help";

    // ctx 带本次执行的全部状态,裸词按顺序被吃掉(PeekWord/PopWord):FindCommand 吃命令词/子命令词下钻;
    // 造实例时命令可以在构造里吃自己的词(help 把剩下的路径词全转成 --commands);PickAction 最后吃动作词。
    // 顺序不能换:先挑动作的话,aix help server 里的 server 会被当成 help 的动作名,报 unknown action。
    // Options=-- 选项(同键可重复=数组)按动作方法的参数名绑定,绑完即弃
    internal static async Task<int> Execute(CliContext ctx)
    {
        var cmd = FindCommand(ctx);

        var meta = Metadata.Get(cmd.AsmName);
        if (meta is null) throw new Exception($"command '{cmd.Path}' assembly not found: {cmd.AsmName}");

        var instance = CreateInstance(cmd, ctx, meta);

        var action = PickAction(cmd, ctx);
        // 动作词之后不许再有裸词:命令行只有路径段与选项,数组走重复键,裸词没有去处
        if (ctx.PeekWord() is { } extra)
            throw new CommandUsageException($"unexpected argument '{extra}'", cmd);

        var method = ResolveMethod(instance, action);
        var args = BindOptions(cmd, action, method, ctx.Options);
        return await Invoke(instance, method, args);
    }

    // 挑动作:头词对上动作名就吃头返回;零词走默认动作(没有默认动作就报缺动作);
    // 有词但对不上任何动作名 = 敲错。命令词/子命令词已在 FindCommand 下钻完,
    // 如 aix server start: server 是 [Command],start 在这里按 [Action] 挑
    private static ActionInfo PickAction(CommandInfo cmd, Context ctx)
    {
        var head = ctx.PeekWord();

        // 头词对上动作名:挑中并吃头(忽略大小写,与命令/子命令同一口径)
        if (head is not null
            && cmd.Actions.FirstOrDefault(a =>
                string.Equals(a.Name, head, NoCase)) is { } named)
        {
            ctx.PopWord();
            return named;
        }

        // 零词 = 没点动作,走默认动作;有动作但没有一个标了默认才是错(纯分组节点已在 FindCommand 拦下)
        if (head is null)
            return cmd.Actions.FirstOrDefault(a => a.Default)
                   ?? throw new CommandUsageException(
                       cmd.Subs.Count > 0
                           ? $"command '{cmd.Path}' requires a sub command or an action"
                           : $"command '{cmd.Path}' requires an action", cmd);

        // 有词但对不上任何动作名:子命令已在 FindCommand 下钻完,这里就是敲错
        throw new CommandUsageException(
            cmd.Subs.Count > 0
                ? $"unknown sub command or action '{head}' for command '{cmd.Path}'"
                : $"unknown action '{head}' for command '{cmd.Path}'", cmd);
    }

    // 命令 dll 走可卸载 ALC（AssemblyLoadContext）: 执行到才经 Assemblies.Require 装进它自己的 ALC,
    // 同一个 dll 再要拿到的是同一份; 它引用的程序集要到第一次用到时才装, 交给谁装见 AssemblyContext.Load。
    // 名字归 Default 侧的命令(help/version 这些住在 aix 自己身上的)由 Require 内部交给 Default 装载。
    // Context 经构造函数进基类;命令类契约见扫描侧 ValidateContract
    private static Command CreateInstance(CommandInfo cmd, Context ctx, Metadata meta)
    {
        var asm = Assemblies.Require(meta.Dll);
        var type = asm.GetType(cmd.Classname) ??
                   throw new Exception($"command class '{cmd.Classname}' not found in {meta.Dll}");
        var ctor = type.GetConstructor(BindingFlags.Public | BindingFlags.Instance | BindingFlags.ExactBinding,
            null, [typeof(Context)], null) ?? throw new MissingMethodException(type.FullName, ".ctor(Context)");
        return (Command)Unwrap(() => ctor.Invoke([ctx]));
    }

    // 执行侧按扫描侧同一口径换回方法:public 实例、声明在本类、带 [Action] 注解、名字精确相等
    //(名字与 ActionInfo 来自同一份 dll,不须忽略大小写)。没标 [Action] 的同名重载、静态同名
    // 方法、基类同名方法都不领——help 的参数表按注解方法生成,绑定的必须是同一个方法。
    // 注解查找显式 inherit: false 钉死:[Action] 不继承,基类标的不会落到派生类方法上
    private static MethodInfo ResolveMethod(Command instance, ActionInfo action)
    {
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        return instance.GetType()
                   .GetMethods(flags)
                   .FirstOrDefault(m =>
                       m.Name == action.Name
                       && m.GetCustomAttribute<ActionAttribute>(false) is not null)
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


    // 逐词下钻:第一个裸词是命令,后面连续对上子命令名的词逐级往下吃,返回最后落定的节点
    private static CommandInfo FindCommand(CliContext ctx)
    {
        // 零词 = 没问任何事,默认给 help 的根清单
        //(没有 --help 选项:help 是命令;零词带的选项没人认领,照常按用法错报)
        var command = ctx.PopWord() ?? HelpCommand;

        // 未知命令 = 用法错;没有具体命令,附不了用法页
        if (ctx.FindCommand(command) is not { } cmd)
            throw new UsageException($"unknown command '{command}'");
        // 逐词吃头，下钻到最深一级命令/子命令；剩下的词留给 PickAction 认动作
        // 用来支持: aix admin sys info 这种无限层级的命令风格
        // 在上面例子中 admin, sys 都是 Command, info 是 action
        while (
            ctx.PeekWord() is { } head
            && cmd.Subs.FirstOrDefault(s =>
                string.Equals(s.Name, head, NoCase)
            ) is { } sub
        )
        {
            ctx.PopWord();
            cmd = sub;
        }

        // 因为最终被执行的必须是 [Command] 类的某个具体 [Action] 方法
        // 如果挑选出来的 [Command] 没有 [Action] 方法，则会无法执行
        // 所以这里要判断挑选出来的 [Command] 的 Action 数量，进行前置判断
        if (cmd.Actions.Count != 0) return cmd;

        var message = ctx.PeekWord() is { } word
            ? $"unknown sub command '{word}' for command '{cmd.Path}'"
            : $"command '{cmd.Path}' requires a sub command";

        throw new CommandUsageException(message, cmd);
    }
}
