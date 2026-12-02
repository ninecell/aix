using Aix.Cli.Core;
using Aix.Cli.Runtime;

namespace SampleHot;

// 热侧样例命令: 本 dll 拷进部署目录、BASEDIR 指过去时被 aix 扫到,
// 第一次执行时经 Assemblies.Require 装进它自己的可卸载 ALC（AssemblyLoadContext）, 不进 Default
[Command("hot-demo", Desc = "热侧样例")]
public sealed class Hot(Context ctx) : Command(ctx)
{
    [Action(true, Desc = "默认动作")]
    public int Run()
    {
        WriteLine("hot run");
        return 0;
    }
}
