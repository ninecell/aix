using System.Reflection;
using System.Runtime.ExceptionServices;
using Aix.Alc;
using Aix.Cli.Core;

namespace Aix.Cli.Runtime;

// 执行器:扫描只读元数据,这里才真加载命令 dll、造实例、挑动作、绑参数、调用。
// 从扫描世界带过来的行李只有 CommandInfo 里的 DllPath+TypeName 等字符串
public static partial class Runner
{
    // ctx 带本次执行的全部状态:命令词/子命令词在分发已吃完,这里吃动作词(PeekWord/PopWord);
    // Options=-- 选项(同键可重复=数组)按动作方法的参数名绑定,绑完即弃
    public static async Task<int> Execute(CommandInfo cmd, Context ctx)
    {
        var action = PickAction(cmd, ctx);

        // 动作词之后不许再有裸词:命令行只有路径段与选项,数组走重复键,裸词没有去处
        if (ctx.PeekWord() is { } extra)
            throw new UsageException($"unexpected argument '{extra}'", cmd);

        var instance = CreateInstance(cmd, ctx);
        var method = ResolveMethod(instance, action);
        var args = BindOptions(cmd, action, method, ctx.Options);
        return await Invoke(instance, method, args);
    }

    // 挑动作:头词对上动作名就吃头返回;零词走默认动作(没有默认动作 = 纯分组节点,报缺动作);
    // 有词但对不上任何动作名 = 敲错。命令词/子命令词在分发(Aix.Run)已下钻完,
    // 如 aix admin server info: admin/Server 是 [Command],info 在这里按 [Action] 挑
    private static ActionInfo PickAction(CommandInfo cmd, Context ctx)
    {
        var head = ctx.PeekWord();

        // 头词对上动作名:挑中并吃头(忽略大小写,与命令/子命令同一口径)
        if (head is not null
            && cmd.Actions.FirstOrDefault(a =>
                string.Equals(a.Name, head, StringComparison.OrdinalIgnoreCase)) is { } named)
        {
            ctx.PopWord();
            return named;
        }

        // 零词 = 没点动作,走默认动作;没有默认动作(纯分组节点)才是错
        if (head is null)
            return cmd.Actions.FirstOrDefault(a => a.Default)
                   ?? throw new UsageException(
                       cmd.Subs.Count > 0
                           ? $"command '{cmd.Path}' requires a sub command or an action"
                           : $"command '{cmd.Path}' requires an action", cmd);

        // 有词但对不上任何动作名:子命令已在分发下钻完,这里就是敲错
        throw new UsageException(
            cmd.Subs.Count > 0
                ? $"unknown sub command or action '{head}' for command '{cmd.Path}'"
                : $"unknown action '{head}' for command '{cmd.Path}'", cmd);
    }

    // 命令 dll 走可卸载 ALC: 第一次执行到才把它的下行依赖装进名册(三步判定见 Registry.Require);
    // 名字归 Default 侧的命令(help/version 这些住在 aix 自己身上的)由 Require 内部交给 Default 装载。
    // Context 经构造函数进基类;命令类契约见扫描侧 ValidateContract
    private static Command CreateInstance(CommandInfo cmd, Context ctx)
    {
        var asm = Assemblies.Require(cmd.Dll);
        var type = asm.GetType(cmd.TypeName) ??
                   throw new Exception($"command class '{cmd.TypeName}' not found in {cmd.Dll}");
        return Activator.CreateInstance(type, ctx) as Command
               ?? throw new Exception($"class '{cmd.TypeName}' is not a Command");
    }

    // 扫描侧只记了方法名,执行侧拿实例的真类型换回可调用的 MethodInfo(仍按忽略大小写匹配)
    private static MethodInfo ResolveMethod(Command instance, ActionInfo action)
    {
        return instance.GetType().GetMethods()
                   .FirstOrDefault(m =>
                       string.Equals(m.Name, action.Name, StringComparison.OrdinalIgnoreCase))
               ?? throw new Exception(
                   $"action method '{action.Name}' not found on '{instance.GetType().FullName}'");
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
            _ => throw new Exception(
                $"action '{method.Name}' must return int or Task<int>")
        };
    }
}
