namespace Loshu.Config;

/// <summary>
/// 配置装配或读取失败（未知配置段/路径、类型不匹配、未定义变量、TOML 语法错误等）。
/// 启动期 fail-fast 的统一载体：装服生成的配置一旦与代码不匹配，第一时间带上下文拒启。
/// </summary>
public sealed class ConfigException(
    string message,
    string? path = null,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    /// <summary>出错的配置路径（如 <c>gateway.addr</c>）；与路径无关的错误为 null。</summary>
    public string? Path { get; } = path;
}
