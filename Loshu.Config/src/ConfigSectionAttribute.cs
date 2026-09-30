namespace Loshu.Config;

/// <summary>
/// 声明 options 类型（见 <see cref="IConfigStore"/>）对应的配置段名。
/// 未标注时按约定推导：类型名去掉 Options 后缀后小写。
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Struct, Inherited = false)]
public sealed class ConfigSectionAttribute(string name) : Attribute
{
    /// <summary>配置段名（TOML 表名 / overlay 路径首段），匹配时大小写不敏感。</summary>
    public string Name { get; } = name;
}
