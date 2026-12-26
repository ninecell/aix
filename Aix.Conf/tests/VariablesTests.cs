using Xunit;

namespace Aix.Conf.Tests;

// 验证命令行变量的解析规则，以及多个来源提供同名变量时的查找顺序。
public class VariablesTests
{
    [Fact]
    public void Chain_先声明者优先()
    {
        var first = Variables.FromDictionary(new Dictionary<string, string>
            { ["X"] = "a", ["ONLY_FIRST"] = "1" });
        var second = Variables.FromDictionary(new Dictionary<string, string>
            { ["X"] = "b", ["ONLY_SECOND"] = "2" });

        var chain = Variables.Chain(first, second);

        Assert.True(chain.TryGet("X", out var x));
        Assert.Equal("a", x);
        Assert.True(chain.TryGet("ONLY_SECOND", out var y));
        Assert.Equal("2", y);
        Assert.True(chain.TryGet("ONLY_FIRST", out var f));
        Assert.Equal("1", f);
        Assert.False(chain.TryGet("MISSING", out _));
    }

    [Fact]
    public void FromArgs_解析var对并忽略其他参数()
    {
        // 变量 B 的值本身含有等号，只有第一个等号分隔名称和值。
        var vars = Variables.FromArgs([
            "--bootstrap", "nodes/game/bootstrap.csx", "--var", "A=1", "--mode", "run", "--var", "B=x=y"
        ]);

        Assert.Equal("1", vars.TryGet("A", out var a) ? a : null);
        Assert.Equal("x=y", vars.TryGet("B", out var b) ? b : null);
    }

    [Fact]
    public void FromArgs_格式错误抛错()
    {
        Assert.Throws<ConfigException>(() => Variables.FromArgs(["--var", "NO_EQUAL"]));
    }

    [Fact]
    public void FromArgs_末尾缺值抛错()
    {
        Assert.Throws<ConfigException>(() => Variables.FromArgs(["--var"]));
    }

    [Fact]
    public void 变量名大小写不敏感()
    {
        var vars = Variables.FromDictionary(new Dictionary<string, string> { ["DB_HOST"] = "1.2.3.4" });

        Assert.True(vars.TryGet("db_host", out var value));
        Assert.Equal("1.2.3.4", value);
    }
}
