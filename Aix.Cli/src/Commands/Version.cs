using System.Reflection;

namespace Aix.Cli.Commands;

[Command("version", Desc = "print the tool version")]
public class Version : ICommand
{
    public int Execute(Context ctx)
    {
        // 版本号取自身程序集的 informational version(MinVer 从 git tag 推导),形如 1.0.100-aix.1
        ctx.Stdout.WriteLine(typeof(Version).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion.Split('+')[0]
            ?? "0.0.0");
        return 0;
    }
}
