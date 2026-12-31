using Aix.Cmd;
using Aix.Cmd.Runtime;
using Xunit;

namespace Aix.Cli.Tests;

// 验证扫描会拒绝不符合要求的选项类型、构造函数和动作参数组合。
public class OptionsContractTests
{
    [Options] private readonly record struct Leaf(int count);
    [Options] private readonly record struct Nested(Leaf child);

    [Options]
    private readonly struct Ambiguous
    {
        public Ambiguous(string name) { }
        public Ambiguous(int count) { }
    }

    [Options]
    private readonly struct Empty
    {
        public Empty() { }
    }

    // 用混合参数、嵌套选项和不合要求的构造函数，验证扫描能指出各自的声明错误。
    // 说明：不标记 [Command]，避免影响正常的命令扫描。
    private sealed class Signatures
    {
        [Action] public int Mixed(string name, Leaf options) => 0;
        [Action] public int NestedOptions(Nested options) => 0;
        [Action] public int AmbiguousConstructor(Ambiguous options) => 0;
        [Action] public int ParameterlessConstructor(Empty options) => 0;
    }

    [Theory]
    [InlineData(nameof(Signatures.Mixed), "must be the only action parameter")]
    [InlineData(nameof(Signatures.NestedOptions), "constructor parameter 'child' must not use nested [Options]")]
    [InlineData(nameof(Signatures.AmbiguousConstructor), "must have exactly one public instance constructor")]
    [InlineData(nameof(Signatures.ParameterlessConstructor), "it must take parameters")]
    public void 发现_拒绝不合法的选项声明(string name, string reason)
    {
        var type = typeof(Signatures);
        var method = Assert.Single(type.GetMethods(), m => m.Name == name);
        var error = Assert.Throws<ContractException>(() => Params.Resolve(type, method, CommandTypes.Runtime));
        Assert.StartsWith($"{type.FullName}.{name}:", error.Message);
        Assert.Contains(reason, error.Message);
    }

    private sealed class RawOptions
    {
        [Action(Raw = true)] public int Run(Leaf options) => 0;
    }

    [Fact]
    public void 发现_Raw不接受选项对象替代原样尾参()
    {
        var error = Assert.Throws<ContractException>(() => Actions.Resolve(typeof(RawOptions), "raw", CommandTypes.Runtime));
        Assert.Contains("string[]", error.Message);
    }
}
