using System.Reflection;
using Aix.Alc;
using Aix.Cmd;
using Aix.Hosting.Booting;

namespace Aix.Hosting.Builtin;

// 为一次管理请求提供命令目录和程序集。
// 说明：内置命令复用当前程序集，业务命令使用独立的临时加载上下文。
internal sealed class NodeCommandScope : IDisposable
{
    // 供新请求使用的节点程序集信息。
    private static NodeAssemblies? _node;
    // 请求开始时的节点程序集信息，确保命令目录与加载方案来自同一版本。
    private readonly NodeAssemblies _snapshot = Volatile.Read(ref _node) ?? throw new UsageException("Node is not ready");
    // 本次请求加载业务命令所用的临时上下文。
    private AssemblyContext? _temporary;

    // 本次请求可用的命令目录。
    internal CommandCatalog Commands => _snapshot.Commands;

    // 更新后续管理请求使用的节点程序集信息。
    internal static void Register(NodeAssemblies node) => Volatile.Write(ref _node, node);

    // 取得指定命令所在的程序集。
    // 注意：一次请求只能加载一次业务命令程序集。
    internal Assembly Resolve(CommandInfo command)
    {
        var hosting = typeof(NodeCommandScope).Assembly;
        if (string.Equals(command.AsmName, hosting.GetName().Name, StringComparison.OrdinalIgnoreCase))
            return hosting;

        if (_temporary is not null) throw new InvalidOperationException("Command scope already in use");
        _temporary = _snapshot.Get(command.AsmName).CreateContext(command.Path);
        return _temporary.Require(command.AsmName);
    }

    // 释放本次请求创建的临时加载上下文。
    public void Dispose() => _temporary?.Dispose();
}
