using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using Aix.Cli.Runtime;
using Aix.Cmd;
using Xunit;

namespace Aix.Cli.Tests;

public class OptionsDefaultTests
{
    private abstract class ConstantBaseAttribute : CustomConstantAttribute { }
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

        foreach (var (method, param) in new[] { (nameof(Signatures.OnConstructor), "count"), (nameof(Signatures.OnAction), "options") })
        {
            var m = type.GetMethod(method)!;
            var error = Assert.Throws<ContractException>(() => Params.OptionsConstructor(m));
            Assert.Contains($"parameter '{param}' must not use a custom constant default", error.Message);
            Assert.Equal(error.Message, Assert.Throws<ContractException>(() => Params.Resolve(type, m)).Message);
        }

        var args = Params.Resolve(type, type.GetMethod(nameof(Signatures.OrdinaryDefaults))!);
        Assert.Collection(args,
            count => Assert.Equal(new ArgInfo("count", "", "int", true, ""), count),
            limit => Assert.Equal(new ArgInfo("limit", "", "int", false, "7"), limit));
    }
}
