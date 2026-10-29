namespace Aix.Conf;

/// <summary>
///     装载配置时的附加设置。装载还需要什么开关都加在这里，不再往 Load 上加参数。
/// </summary>
public sealed class LoadOptions
{
    /// <summary>
    ///     字符串里 ${VAR} 的取值来源（环境变量、命令行参数或现成字典，见 <see cref="ConfigVariables" />）。
    ///     不设置时当成空变量源：字符串里出现没有默认值的 ${VAR} 会报错。
    /// </summary>
    public ConfigVariables? Variables { get; init; }
}
