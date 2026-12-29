using Aix.Conf;

namespace Aix.Hosting.Configs;

// 定义节点配置文件中 [node] 段的配置项。
// ReSharper disable once ClassNeverInstantiated.Global
public sealed record NodeSection : Section
{
    // 节点配置的段名。
    public override string SectionName => "node";

    // 节点类型，用于选择对应的编排方法。
    [Item("server type", Required = true)] public string Type { get; init; } = "";

    // 节点的正整数编号。
    [Item("server id", Required = true)] public int Id { get; init; }

    // 节点名称。
    [Item("server name", Required = true)] public string Name { get; init; } = "";

    // 节点的启动模式。
    // 说明：启动时以命令行传入的值为准，默认使用 run。
    [Item("start mode")] public string Mode { get; set; } = Modes.Run;

    // 节点接收管理命令的端口，取值范围为 1 到 65535。
    [Item("admin port", Required = true)] public int AdminPort { get; init; }

    // 是否启用守护进程模式。
    [Item("daemon")] public bool Daemon { get; set; }

    // 编排结束后核对启动参数，避免附加配置改变已选的入口、启动模式或管理端口。
    internal void CheckUnchanged(NodeSection actual)
    {
        if (!string.Equals(Type, actual.Type, StringComparison.OrdinalIgnoreCase) || Id != actual.Id ||
            Name != actual.Name || Mode != actual.Mode || AdminPort != actual.AdminPort || Daemon != actual.Daemon)
            throw new ConfigException("Orchestration cannot override node settings");
    }

    // 检查必填项、节点编号和管理端口，返回所有校验错误。
    public override bool Validate(out List<string> messages)
    {
        base.Validate(out messages);
        if (Id <= 0) messages.Add($"'{SectionName}.id' must be greater than 0");
        if (AdminPort <= 0) messages.Add($"'{SectionName}.adminPort' must be greater than 0");
        if (AdminPort > 65535) messages.Add($"'{SectionName}.adminPort' must not exceed 65535");
        return messages.Count == 0;
    }
}
