namespace Aix.Conf;

/// <summary>
///     为 <see cref="Config" /> 指定加载配置时使用的变量来源。
/// </summary>
public sealed class LoadOptions
{
    /// <summary>
    ///     字符串里 ${VAR} 的取值来源（环境变量、命令行参数或现成字典，见 <see cref="Conf.Variables" />）。
    ///     不设置时当成空变量源：字符串里出现没有默认值的 ${VAR} 会报错。
    /// </summary>
    public Variables? Variables { get; init; }
}
