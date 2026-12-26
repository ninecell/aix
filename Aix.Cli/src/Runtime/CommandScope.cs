using System.Reflection;
using Aix.Alc;
using Aix.Cmd;

namespace Aix.Cli.Runtime;

// 为一次命令调用装载所选程序集，动作结束后释放本次创建的环境。
internal sealed class CommandScope(CommandCatalog commands) : IDisposable
{
    // 本次调用创建的装载环境，复用已有程序集时为 null。
    private AssemblyContext? _context;
    // 在异步动作结束前避免共享环境提前卸载。
    private ContextAccess? _access;

    // 从与命令清单匹配的进程版本中取得命令程序集。
    internal Assembly Resolve(CommandInfo cmd)
    {
        var assemblies = Assemblies.Current;
        if (commands.Version != assemblies.Id) throw new Exception("Command catalog is out of date");
        var self = typeof(Aix).Assembly;
        if (cmd.AsmName == self.GetName().Name) return self;

        var meta = assemblies.Get(cmd.AsmName)
                   ?? throw new Exception($"assembly '{cmd.AsmName}' is not registered");
        if (Defaults.TryLoad(meta.Dll) is { } existing)
        {
            if (existing.ManifestModule.ModuleVersionId != meta.Guid)
                throw new FileLoadException($"Default assembly mismatch: {meta.Dll}");
            return existing;
        }

        if (_context is not null) throw new InvalidOperationException("Command scope already in use");
        _context = assemblies.CreateContext(cmd.Path, cmd.AsmName, typeof(Command).Assembly);
        _access = _context.Acquire();
        return _context.Require(cmd.AsmName);
    }

    // 停止接受新访问，再归还本次调用的访问凭证。
    public void Dispose()
    {
        using (_access)
        {
            _context?.Dispose();
        }
    }
}
