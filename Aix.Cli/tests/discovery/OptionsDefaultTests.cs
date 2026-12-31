using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aix.Cmd;
using Aix.Cmd.Runtime;
using Xunit;

namespace Aix.Cli.Tests;

// 验证运行时和只读元数据扫描都拒绝为选项对象参数或其构造参数指定自定义常量。
// 说明：构造参数只有 [Optional] 而没有默认值时，对应选项仍然必填。
public class OptionsDefaultTests
{
    private abstract class ConstantBaseAttribute : CustomConstantAttribute { }
    // 在读取常量值时抛出异常，验证扫描只检查特性声明，不执行取值代码。
    private sealed class ThrowingConstantAttribute : ConstantBaseAttribute
    {
        public override object Value => throw new InvalidOperationException("constant getter ran");
    }

    [Options] private readonly record struct Invalid([param: ThrowingConstant] int count);
    [Options] private readonly record struct Valid([param: Optional] int count, int limit = 7);

    private sealed class Signatures
    {
        public int OnConstructor(Invalid options) => 0;
        public int OnAction([ThrowingConstant] Valid options) => 0;
        public int OrdinaryDefaults(Valid options) => 0;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 自定义常量一律拒绝_Optional本身不是默认值(bool metadataOnly)
    {
        var type = typeof(Signatures);
        using var mlc = metadataOnly ? new MetadataLoadContext(new PathAssemblyResolver(
            Directory.GetFiles(RuntimeEnvironment.GetRuntimeDirectory(), "*.dll")
                .Append(type.Assembly.Location).Append(typeof(OptionsAttribute).Assembly.Location))) : null;
        if (mlc is not null) type = mlc.LoadFromAssemblyPath(type.Assembly.Location).GetType(type.FullName!, true)!;

        var contracts = mlc is null ? CommandTypes.Runtime : CommandDiscoverTests.Contracts(mlc);
        foreach (var (method, param) in new[] { (nameof(Signatures.OnConstructor), "count"), (nameof(Signatures.OnAction), "options") })
        {
            var m = type.GetMethod(method)!;
            var error = Assert.Throws<ContractException>(() => Params.OptionsConstructor(m, contracts));
            Assert.Contains($"parameter '{param}' must not use a custom constant default", error.Message);
            Assert.Equal(error.Message, Assert.Throws<ContractException>(() => Params.Resolve(type, m, contracts)).Message);
        }

        var args = Params.Resolve(type, type.GetMethod(nameof(Signatures.OrdinaryDefaults))!, contracts);
        Assert.Collection(args,
            count => Assert.Equal(new ArgInfo("count", "", "int", true, ""), count),
            limit => Assert.Equal(new ArgInfo("limit", "", "int", false, "7"), limit));
    }
}
