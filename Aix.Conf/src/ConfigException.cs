namespace Aix.Conf;

/// <summary>
/// 报告配置解析、变量展开、路径查找或类型转换中的错误。
/// 能确定出错的配置项时，可从 <see cref="Path"/> 取得它的路径。
/// </summary>
public sealed class ConfigException(
    string message,
    string? path = null,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>出错的配置路径。异常未提供路径时为 null。</summary>
    public string? Path { get; } = path;
}
