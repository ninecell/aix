namespace Aix.Conf;

/// <summary>
///     为 <see cref="Config" /> 指定加载配置时使用的变量来源。
/// </summary>
public sealed class LoadOptions
{
    /// <summary>
    ///     字符串里 ${VAR} 的取值来源（环境变量、命令行参数或现成字典，见 <see cref="Conf.Variables" />）。
    ///     注意：默认不读取环境变量或命令行参数。未提供变量源时，没有默认值的 ${VAR} 会导致加载失败。
    /// </summary>
    public Variables? Variables { get; init; }
}
