using System.Reflection;
using Aix.Cmd;

namespace Aix.Cli.Builtin;

// 显示当前命令行工具的版本。
[Command("version", Desc = "print the tool version", Extensible = false)]
internal sealed class Version(CommandContext ctx) : Command(ctx)
{
    // 输出程序集版本信息中的版本号，保留预发布标识并去掉构建元数据。
    // 说明：缺少版本信息时显示 0.0.0。
    [Action(Default = true)]
    public int Print()
    {
        WriteLine(typeof(Version).Assembly
                      .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                      ?.InformationalVersion.Split('+')[0]
                  ?? "0.0.0");
        return 0;
    }
}
