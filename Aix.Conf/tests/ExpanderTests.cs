using Xunit;

namespace Aix.Conf.Tests;

// 验证字符串中的变量如何取值，以及哪些美元符号应按原文保留。
public class ExpanderTests
{
    // 为每个用例单独提供变量，避免依赖进程环境。
    private static Variables Vars(params (string Key, string Value)[] pairs)
    {
        return Variables.FromDictionary(pairs.ToDictionary(p => p.Key, p => p.Value));
    }

    [Fact]
    public void 展开已定义变量()
    {
        Assert.Equal("game1001", Expander.Expand("game${NODE}", Vars(("NODE", "1001"))));
    }

    [Fact]
    public void 字符串内局部替换()
    {
        Assert.Equal("0.0.0.0:10010", Expander.Expand("${HOST}:10010", Vars(("HOST", "0.0.0.0"))));
    }

    [Fact]
    public void 未定义且无默认_抛错()
    {
        Assert.Throws<ConfigException>(() => Expander.Expand("${MISSING}", Variables.Empty));
    }

    [Fact]
    public void 未定义时使用默认值()
    {
        Assert.Equal("0.0.0.0:10010", Expander.Expand("${HOST:-0.0.0.0}:10010", Variables.Empty));
    }

    [Fact]
    public void 已定义时默认值不生效()
    {
        Assert.Equal("real", Expander.Expand("${HOST:-fallback}", Vars(("HOST", "real"))));
    }

    [Fact]
    public void 默认值可为空串()
    {
        Assert.Equal("x", Expander.Expand("x${A:-}", Variables.Empty));
    }

    [Fact]
    public void 美元符号转义()
    {
        // 即使 A 有值，转义后的占位符也应保留原文。
        Assert.Equal("${A}", Expander.Expand("$${A}", Vars(("A", "1"))));
    }

    [Fact]
    public void 单次展开不递归()
    {
        Assert.Equal("${B}", Expander.Expand("${A}", Vars(("A", "${B}"))));
    }

    [Fact]
    public void 无占位符原样返回()
    {
        Assert.Equal("plain/value", Expander.Expand("plain/value", Variables.Empty));
    }

    [Fact]
    public void 裸美元按字面处理()
    {
        Assert.Equal("a$b", Expander.Expand("a$b", Variables.Empty));
    }

    [Fact]
    public void 未闭合占位符抛错()
    {
        Assert.Throws<ConfigException>(() => Expander.Expand("${A", Variables.Empty));
    }

    [Fact]
    public void 空变量名抛错()
    {
        Assert.Throws<ConfigException>(() => Expander.Expand("${}", Variables.Empty));
        Assert.Throws<ConfigException>(() => Expander.Expand("${:-x}", Variables.Empty));
    }
}
