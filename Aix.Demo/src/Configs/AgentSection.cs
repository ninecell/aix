using Aix.Conf;

namespace Aix.Demo.Configs;

// Agent 的配置段: conf/agent.toml 的 [agent]。
// [Service(Conf)] 槽声明它, Booter 起服务前校验段在不在、合不合法,
// 服务里用 Configure.Get<AgentSection>() 取用
public sealed record AgentSection : Section
{
    public override string SectionName => "agent";

    [Desc("tick interval in seconds")] public int Interval { get; set; } = 10;

    [Desc("label")] public string Label { get; set; } = "";
}
