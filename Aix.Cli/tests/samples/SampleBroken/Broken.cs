using Aix.Cmd;

namespace SampleBroken;

// 违约样例命令: 动作参数的类型不在支持面上(没有对应的命令行形态), 被扫描到时记一条问题、aix 不启动。
// 测试按路径读本工程的编译产物, 不引用程序集: 句子里的类全名在测试里写死
[Command("broken-demo")]
public sealed class Broken(Context ctx) : Command(ctx)
{
    [Action(true)]
    public int Run(Uri address)
    {
        return 0;
    }
}
