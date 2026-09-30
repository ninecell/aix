namespace Loshu.Config;

/// <summary>
/// 配置相关的错误都用这个异常抛出：TOML 语法错误、变量未定义、路径/键不存在、类型转换失败等。
/// 出错时消息会带上具体位置；和配置路径相关的错误，可以从 <see cref="Path"/> 拿到出错的路径。
/// </summary>
public sealed class ConfigException(
    string message,
    string? path = null,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>出错的配置路径；与路径无关的错误为 null。</summary>
    public string? Path { get; } = path;
}
