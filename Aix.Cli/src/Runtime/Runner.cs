using System.Reflection;
using Aix.Alc;
using Aix.Cmd;

namespace Aix.Cli.Runtime;

internal static class Runner
{
    internal static Task<int> Execute(Context ctx)
    {
        return CommandRunner.Execute(ctx, ResolveAssembly);
    }

    private static Assembly ResolveAssembly(CommandInfo cmd)
    {
        // 自加载阶段直接读取这份程序集；构建前不依赖部署扫描的名册。
        var own = typeof(Aix).Assembly;
        if (string.Equals(cmd.AsmName, own.GetName().Name, StringComparison.OrdinalIgnoreCase)) return own;

        var meta = Metadata.Get(cmd.AsmName)
                   ?? throw new Exception($"command '{cmd.Path}' assembly not found: {cmd.AsmName}");
        return Assemblies.Require(meta.Dll);
    }
}
