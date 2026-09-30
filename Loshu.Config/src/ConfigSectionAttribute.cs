namespace Loshu.Config;

/// <summary>
/// 声明 options 类型对应的配置段名，如 <c>[ConfigSection("ems")]</c>。
/// 未标注时按约定推导：类型名去掉 Options 后缀后小写（<c>GatewayOptions</c> → <c>gateway</c>）。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class ConfigSectionAttribute(string name) : Attribute
{
    /// <summary>配置段名（TOML 表名 / overlay 路径首段），匹配时大小写不敏感。</summary>
    public string Name { get; } = name;
}
