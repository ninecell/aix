using System.Reflection;
using System.Reflection.Emit;
using Aix.Cmd;
using Aix.Cmd.Runtime;
using Xunit;

namespace Aix.Cli.Tests;

public class OptionNameTests
{
    // 参数名按 C# 命名走:record 括号里的参数就是属性,大写开头
    [Options] private readonly record struct Range(int Start = 3, int End = 8);

    private sealed class Signatures
    {
        public int OnRecord(Range options) => 0;

        // Count 故意大写开头:平铺参数按约定该小写(Rider 会提示改名),这里要验大写开头的也会转
        public int Flat(int Count, string note = "") => 0;
    }

    [Fact]
    public void 选项名_参数首字母大写的转成小写_本来就小写的原样()
    {
        var type = typeof(Signatures);

        // 选项对象和平铺参数两种声明方式走同一条规则
        var onRecord = Params.Resolve(type, type.GetMethod(nameof(Signatures.OnRecord))!);
        Assert.Equal(["end", "start"], onRecord.Select(a => a.Name));

        var flat = Params.Resolve(type, type.GetMethod(nameof(Signatures.Flat))!);
        Assert.Equal(["count", "note"], flat.Select(a => a.Name));
    }

    [Fact]
    public void 参数_没有名字的报契约错()
    {
        // C# 写不出没有名字的参数,只能现造一个:给参数登记一个空名字。
        // 不登记的话,GetParameters() 自己就先抛 NullReferenceException,轮不到框架检查
        var module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Nameless"), AssemblyBuilderAccess.Run)
            .DefineDynamicModule("Nameless");
        var builder = module.DefineType("Sample", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed);
        var method = builder.DefineMethod("Act", MethodAttributes.Public | MethodAttributes.Static, typeof(int), [typeof(int)]);
        method.DefineParameter(1, ParameterAttributes.None, "");
        var type = builder.CreateType()!;

        var error = Assert.Throws<ContractException>(() => Params.Resolve(type, type.GetMethod("Act")!));
        Assert.Equal("Sample.Act: action parameter #1 must be named", error.Message);
    }
}
