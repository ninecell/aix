using Xunit;

namespace Aix.Config.Tests;

public class ConfigExpanderTests
{
    private static ConfigVariables Vars(params (string Key, string Value)[] pairs)
    {
        return ConfigVariables.FromDictionary(pairs.ToDictionary(p => p.Key, p => p.Value));
    }

    [Fact]
    public void 展开已定义变量()
    {
        Assert.Equal("game1001", ConfigExpander.Expand("game${NODE}", Vars(("NODE", "1001"))));
    }

    [Fact]
    public void 字符串内局部插值()
    {
        Assert.Equal("0.0.0.0:10010", ConfigExpander.Expand("${HOST}:10010", Vars(("HOST", "0.0.0.0"))));
    }

    [Fact]
    public void 未定义且无默认_抛错()
    {
        Assert.Throws<ConfigException>(() => ConfigExpander.Expand("${MISSING}", ConfigVariables.Empty));
    }

    [Fact]
    public void 未定义时使用默认值()
    {
        Assert.Equal("0.0.0.0:10010", ConfigExpander.Expand("${HOST:-0.0.0.0}:10010", ConfigVariables.Empty));
    }

    [Fact]
    public void 已定义时默认值不生效()
    {
        Assert.Equal("real", ConfigExpander.Expand("${HOST:-fallback}", Vars(("HOST", "real"))));
    }

    [Fact]
    public void 默认值可为空串()
    {
        Assert.Equal("x", ConfigExpander.Expand("x${A:-}", ConfigVariables.Empty));
    }

    [Fact]
    public void 美元符号转义()
    {
        Assert.Equal("${A}", ConfigExpander.Expand("$${A}", Vars(("A", "1"))));
    }

    [Fact]
    public void 单次展开不递归()
    {
        Assert.Equal("${B}", ConfigExpander.Expand("${A}", Vars(("A", "${B}"))));
    }

    [Fact]
    public void 无占位符原样返回()
    {
        Assert.Equal("plain/value", ConfigExpander.Expand("plain/value", ConfigVariables.Empty));
    }

    [Fact]
    public void 裸美元按字面处理()
    {
        Assert.Equal("a$b", ConfigExpander.Expand("a$b", ConfigVariables.Empty));
    }

    [Fact]
    public void 未闭合占位符抛错()
    {
        Assert.Throws<ConfigException>(() => ConfigExpander.Expand("${A", ConfigVariables.Empty));
    }

    [Fact]
    public void 空变量名抛错()
    {
        Assert.Throws<ConfigException>(() => ConfigExpander.Expand("${}", ConfigVariables.Empty));
        Assert.Throws<ConfigException>(() => ConfigExpander.Expand("${:-x}", ConfigVariables.Empty));
    }
}
