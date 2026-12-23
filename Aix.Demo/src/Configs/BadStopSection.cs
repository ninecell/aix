using Aix.Conf;

namespace Aix.Demo.Configs;

// BadStop 的配置段: conf/badstop.toml 的 [badstop]。
// [ServiceDescriptor(Conf)] 槽声明它, Booter 起服务前校验段在不在、合不合法
public sealed record BadStopSection : Section
{
    public override string SectionName => "badstop";

    // 前 N 次停止请求都失败(演示停服失败保活);0 = 不失败, 行为与普通服务一致
    [Item("fail the first N stop requests (0 = normal)")] public int FailTimes { get; set; } = 0;
}
