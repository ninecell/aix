using System.Reflection;
using Aix.Cli.Core;
using Aix.Cli.Runtime;

namespace Aix.Cli.Commands;

[Command("version", Desc = "print the tool version")]
public class Version(Context ctx) : Command(ctx)
{
    [Action(true)]
    public int Print()
    {
        // 版本号取自身程序集的 informational version(MinVer 从 git tag 推导),形如 1.0.100-aix.1
        Context.WriteLine(typeof(Version).Assembly
                              .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                              ?.InformationalVersion.Split('+')[0]
                          ?? "0.0.0");
        return 0;
    }
}
