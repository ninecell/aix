using System.Reflection;
using Aix.Alc;
using Aix.Cmd;
using Aix.Hosting.Booting;

namespace Aix.Hosting.Builtin;

// 每次请求只选一个命令。宿主命令复用现有类型，业务命令在独立的临时环境中执行。
internal sealed class NodeCommandScope : IDisposable
{
    private static NodeAssemblies? _node;
    private readonly NodeAssemblies _snapshot = Volatile.Read(ref _node) ?? throw new UsageException("Node is not ready");
    private AssemblyContext? _temporary;

    internal CommandCatalog Commands => _snapshot.Commands;

    internal static void Register(NodeAssemblies node) => Volatile.Write(ref _node, node);

    internal Assembly Resolve(CommandInfo command)
    {
        var hosting = typeof(NodeCommandScope).Assembly;
        if (string.Equals(command.AsmName, hosting.GetName().Name, StringComparison.OrdinalIgnoreCase))
            return hosting;

        if (_temporary is not null) throw new InvalidOperationException("Command scope already in use");
        _temporary = ContextRegistry.CreateTemporary(command.Path, _snapshot.Get(command.AsmName));
        return _temporary.LoadFromAssemblyName(new AssemblyName(command.AsmName));
    }

    public void Dispose() => _temporary?.Dispose();
}
