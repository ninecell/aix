using Aix.Conf;

namespace Aix.Demo.Configs;

// 定义 conf/badstop.toml 中模拟停服失败的配置。
public sealed record BadStopSection : Section
{
    // 模拟停服失败的服务所用的配置段名。
    public override string SectionName => "badstop";

    // 首次成功停服前要模拟的失败次数，设为 0 表示不模拟失败。
    [Item("fail the first N stop requests (0 = normal)")] public int FailTimes { get; set; } = 0;
}
