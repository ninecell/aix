using System.Reflection;
using System.Reflection.Emit;
using Aix.Cmd;
using Aix.Cmd.Runtime;
using Xunit;

namespace Aix.Cli.Tests;

// 验证选项名的首字母转换规则，以及参数缺少名称时的错误提示。
public class OptionNameTests
{
    // 提供以大写字母开头的位置参数，模拟记录类型常用的属性命名方式。
    [Options] private readonly record struct Range(int Start = 3, int End = 8);

    private sealed class Signatures
    {
        public int OnRecord(Range options) => 0;

        // 用大写开头的 Count 检查普通方法参数也遵循相同的选项命名规则。
        public int Flat(int Count, string note = "") => 0;
    }

    [Fact]
    public void 选项名_参数首字母大写的转成小写_本来就小写的原样()
    {
        var type = typeof(Signatures);

        var onRecord = Params.Resolve(type, type.GetMethod(nameof(Signatures.OnRecord))!, CommandTypes.Runtime);
        Assert.Equal(["end", "start"], onRecord.Select(a => a.Name));

        var flat = Params.Resolve(type, type.GetMethod(nameof(Signatures.Flat))!, CommandTypes.Runtime);
        Assert.Equal(["count", "note"], flat.Select(a => a.Name));
    }

    [Fact]
    public void 参数_没有名字的报契约错()
    {
        // C# 不允许省略参数名，因此使用反射显式登记空名称。
        // 若省略参数登记，读取参数时就会失败，无法检查框架的错误提示。
        var module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Nameless"), AssemblyBuilderAccess.Run)
            .DefineDynamicModule("Nameless");
        var builder = module.DefineType("Sample", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var method = builder.DefineMethod("Act", MethodAttributes.Public | MethodAttributes.Static, typeof(int), [typeof(int)]);
        method.DefineParameter(1, ParameterAttributes.None, "");
        var type = builder.CreateType()!;

        var error = Assert.Throws<ContractException>(() => Params.Resolve(type, type.GetMethod("Act")!, CommandTypes.Runtime));
        Assert.Equal("Sample.Act: action parameter #1 must be named", error.Message);
    }
}
