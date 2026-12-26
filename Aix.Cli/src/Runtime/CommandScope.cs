using System.Reflection;
using Aix.Alc;
using Aix.Cmd;
using Aix.Cmd.Runtime;

namespace Aix.Cli.Runtime;

// 一次调用只加载选中的命令。装载环境归这次调用，启动时的程序集只交给命令上下文保管。
internal sealed class CommandScope
{
    private AssemblyContext? _context;
    private ContextAccess? _access;

    internal CommandScope(string[] args, Assemblies assemblies, CommandCatalog commands)
    {
        if (commands.Version != assemblies.Id) throw new Exception("Command catalog is out of date");
        Context = new CommandContext(args, assemblies, commands);
    }

    internal CommandContext Context { get; }

    internal async Task<int> Execute()
    {
        try
        {
            return await CommandRunner.Execute(Context, Resolve);
        }
        finally
        {
            // 谁创建谁释放。等异步动作结束后再关闭环境，即使进程马上退出也一样。
            using (_access)
            {
                _context?.Dispose();
            }
        }
    }

    private Assembly Resolve(CommandInfo cmd)
    {
        var self = typeof(Aix).Assembly;
        if (cmd.AsmName == self.GetName().Name) return self;

        var assemblies = Context.StartupAssemblies<Assemblies>();
        var meta = assemblies.Get(cmd.AsmName)
                   ?? throw new Exception($"assembly '{cmd.AsmName}' is not registered");
        if (Defaults.TryLoad(meta.Dll) is { } existing)
        {
            if (existing.ManifestModule.ModuleVersionId != meta.Guid)
                throw new FileLoadException($"Default assembly mismatch: {meta.Dll}");
            return existing;
        }

        _context = assemblies.CreateContext(cmd.Path, cmd.AsmName, typeof(Command).Assembly);
        _access = _context.Acquire();
        return _context.Require(cmd.AsmName);
    }
}
