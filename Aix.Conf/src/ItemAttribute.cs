namespace Aix.Conf;

/// <summary>
///     在配置属性上标明用途和是否必填。
///     <see cref="Section.Sample" /> 会把 <see cref="Desc" /> 的每一行写成注释，
///     <see cref="Section.Validate" /> 则根据 <see cref="Required" /> 检查必填项。
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public class ItemAttribute(string desc) : Attribute
{
    ///     <summary>写入配置样本的说明文字，可以有多行。</summary>
    public string Desc { get; init; } = desc;

    /// <summary>
    ///     指定校验时是否要求该项有值。
    ///     注意：必填项不能为 null、空字符串或纯空白字符串，0 和 false 都算有值。需要检查取值范围时，请在配置段子类中重写 <see cref="Section.Validate" />。
    /// </summary>
    public bool Required { get; init; }
}
