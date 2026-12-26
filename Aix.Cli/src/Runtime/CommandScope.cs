using System.Reflection;
using Aix.Alc;
using Aix.Cmd;
using Aix.Cmd.Runtime;

namespace Aix.Cli.Runtime;

// 管理一次命令执行所需的上下文和程序集加载资源。
internal sealed class CommandScope
{
    // 为本次调用单独创建的加载上下文，复用现有程序集时为 null。
    private AssemblyContext? _context;
    // 在命令执行期间保持加载上下文可用的访问凭据。
    private ContextAccess? _access;

    // 用同一次扫描得到的程序集集合和命令表创建调用上下文。
    internal CommandScope(string[] args, Assemblies assemblies, CommandCatalog commands)
    {
        if (commands.Version != assemblies.Id) throw new Exception("Command catalog is out of date");
        Context = new CommandContext(args, assemblies, commands);
    }

    // 本次执行使用的命令上下文。
    internal CommandContext Context { get; }

    // 执行命令并在动作结束后释放本次创建的加载资源。
    internal async Task<int> Execute()
    {
        try
        {
            return await CommandRunner.Execute(Context, Resolve);
        }
        finally
        {
            // 异步动作结束前仍可能访问程序集，即使执行失败也要在结束后释放资源。
            using (_access)
            {
                _context?.Dispose();
            }
        }
    }

    // 获取命令所在的程序集，必要时为本次调用创建加载上下文。
    // 注意：复用默认上下文中的程序集前，必须确认模块版本与扫描结果一致。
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
