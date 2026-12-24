using Aix.Conf;

namespace Aix.Hosting.Configs;

// 节点配置(conf/<name>.toml)中的 [node] section
// ReSharper disable once ClassNeverInstantiated.Global
public sealed record NodeSection : Section
{
    // 段名与 ConfigName 同源：静态调用点用常量，经实例读用这个
    public override string SectionName => "node";

    [Item("server type", Required = true)] public string Type { get; init; } = "";

    [Item("server id", Required = true)] public int Id { get; init; }

    [Item("server name", Required = true)] public string Name { get; init; } = "";

    // start mode(从命令行传入;配置文件里写了会被命令行的值覆盖)
    [Item("start mode")] public string Mode { get; set; } = Modes.Run;

    [Item("admin port", Required = true)] public int AdminPort { get; init; }

    [Item("daemon")] public bool Daemon { get; set; }

    [Item("manifest file", Required = true)]
    public string Manifest { get; init; } = "";

    // 校验 [node] 配置是否合法（必填项走 Item 注解，范围类检查在这里补）
    public override bool Validate(out List<string> messages)
    {
        base.Validate(out messages);
        if (Id <= 0) messages.Add($"'{SectionName}.id' must be greater than 0");
        if (AdminPort <= 0) messages.Add($"'{SectionName}.adminPort' must be greater than 0");
        if (AdminPort > 65535) messages.Add($"'{SectionName}.adminPort' must not exceed 65535");
        return messages.Count == 0;
    }
}
