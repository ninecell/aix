namespace Aix.Conf;

/// <summary>
///     配置项说明：挂在段类型的属性上，写这一项的含义和是否必填。Desc 可以多行，
///     样本里逐行渲染成 # 注释。
///     <see cref="Section.Sample" /> 用 <see cref="Desc" /> 生成样本里的注释；
///     <see cref="Section.Validate" /> 用 <see cref="Required" /> 做必填校验。
/// </summary>
[AttributeUsage(AttributeTargets.Property)]
public class ItemAttribute(string desc) : Attribute
{
    /// <summary>这一项的说明文字，进 toml 样本的注释行。</summary>
    public string Desc { get; init; } = desc;

    /// <summary>
    ///     是否必填：字符串须非空白、其余引用类型须非 null；值类型没有"缺"的概念，标了也不查
    ///     （范围类检查如 id &gt; 0 在子类的 Validate override 里自己写）。
    /// </summary>
    public bool Required { get; init; }
}
