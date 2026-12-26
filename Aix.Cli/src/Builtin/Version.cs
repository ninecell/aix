using System.Reflection;
using Aix.Cmd;

namespace Aix.Cli.Builtin;

[Command("version", Desc = "print the tool version", Extensible = false)]
internal sealed class Version(CommandContext ctx) : Command(ctx)
{
    [Action(Default = true)]
    public int Print()
    {
        // 版本号取自身程序集的 informational version(MinVer 从 git tag 推导),形如 1.0.100-aix.1
        WriteLine(typeof(Version).Assembly
                      .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                      ?.InformationalVersion.Split('+')[0]
                  ?? "0.0.0");
        return 0;
    }
}
