using Aix.Conf;

namespace Aix.Demo.Configs;

// 定义 conf/agent.toml 中 [agent] 段的配置项。
public sealed record AgentSection : Section
{
    // 回声服务的配置段名。
    public override string SectionName => "agent";

    // 配置的定时间隔，单位为秒。
    // 说明：示例只记录该值，不启动定时任务。
    [Item("tick interval in seconds")] public int Interval { get; set; } = 10;

    // 回声服务启动时写入日志的标签。
    [Item("label")] public string Label { get; set; } = "";
}
