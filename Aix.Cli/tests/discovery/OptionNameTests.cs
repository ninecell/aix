using System.Reflection;
using Aix.Cli.Runtime;
using Aix.Cmd;
using Xunit;

namespace Aix.Cli.Tests;

public class OptionNameTests
{
    // 参数名按 C# 命名走:record 括号里的参数就是属性,大写开头
    [Options] private readonly record struct Range(int Start = 3, int End = 8);

    private sealed class Signatures
    {
        public int OnRecord(Range options) => 0;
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
}
