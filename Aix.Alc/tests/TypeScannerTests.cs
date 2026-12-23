using System.Reflection;
using System.Reflection.Emit;
using Xunit;

namespace Aix.Alc.Tests;

public class TypeScannerTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-types-");

    public TypeScannerTests()
    {
        Samples.RequireAll();
        Metadata.Clear();
    }

    public void Dispose()
    {
        Metadata.Clear();
        _dir.Delete(true);
    }

    [Fact]
    public void 省略文件时取扫描时的名册_空集合不表示全量()
    {
        using var before = TypeScanner.Scan();
        Metadata.Scan([Path.GetDirectoryName(Samples.A)!]);
        using var all = TypeScanner.Scan();
        using var empty = TypeScanner.Scan([]);
        Assert.Empty(before);
        Assert.Empty(empty);
        Assert.Equal(["SampleA.Alpha", "SampleB.Beta"], all.Select(t => t.FullName).Order());
    }

    [Fact]
    public void 同一快照可重复筛选_修改结果不影响后续查询()
    {
        using var types = TypeScanner.Scan([Samples.B, Samples.A]);
        var found = types.FindAll(t => t.Name == "Beta");
        var beta = Assert.Single(found);
        Assert.Equal(["Beta", "Alpha"], types.Select(t => t.Name));
        found[0] = types[1];
        Assert.Same(beta, Assert.Single(types.FindAll(t => t.Name == "Beta")));
        Assert.Empty(types.FindAll(_ => false));
    }

    [Fact]
    public void 筛选异常不计入文件错误_失败后可继续查询()
    {
        var problems = new List<string>();
        using var types = TypeScanner.Scan([Samples.B], problems);
        Assert.Throws<ArgumentNullException>(() => types.FindAll(null!));
        Assert.Throws<InvalidOperationException>(() => types.FindAll(_ => throw new InvalidOperationException()));
        Assert.Empty(problems);
        Assert.Single(types);
    }

    [Fact]
    public void 同一快照内类型一致_不同快照之间独立()
    {
        var file = typeof(Metadata).Assembly.Location;
        using var first = TypeScanner.Scan([file, Path.Combine(Path.GetDirectoryName(file)!, ".", Path.GetFileName(file))]);
        using var second = TypeScanner.Scan([file]);
        var type = first.Resolve<Metadata>();
        Assert.NotSame(typeof(Metadata), type);
        Assert.Same(type, first.Resolve(typeof(Metadata)));
        Assert.Single(first, t => t == type);
        Assert.NotEqual(type, second.Resolve<Metadata>());
        Assert.False(first.Resolve<IDisposable>().IsAssignableFrom(second.Resolve<TypeSnapshot>()));
        Assert.True(second.Resolve<IDisposable>().IsAssignableFrom(second.Resolve<TypeSnapshot>()));
        first.Dispose();
        Assert.Throws<ObjectDisposedException>(() => first.Resolve<Metadata>());
        Assert.Throws<ObjectDisposedException>(() => first.Count);
        Assert.Throws<ObjectDisposedException>(() => first[0]);
        Assert.Throws<ObjectDisposedException>(() => first.FindAll(_ => true));
        Assert.Contains(second.Resolve<Metadata>(), second);
    }

    [Fact]
    public void 快照释放后_已经取得的枚举器也不能再返回类型()
    {
        using var types = TypeScanner.Scan([typeof(Metadata).Assembly.Location]);
        using var enumerator = types.GetEnumerator();
        Assert.True(enumerator.MoveNext());
        types.Dispose();
        Assert.Throws<ObjectDisposedException>(() => enumerator.Current);
        Assert.Throws<ObjectDisposedException>(() => enumerator.MoveNext());
    }

    [Fact]
    public void 扫描中途失败_未返回快照也释放先前打开的文件()
    {
        var file = Path.Combine(_dir.FullName, "SampleB.dll");
        File.Copy(Samples.B, file);
        var missing = Path.Combine(_dir.FullName, "missing.dll");
        Assert.Throws<FileNotFoundException>(() => TypeScanner.Scan([file, missing]));
        using var exclusive = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void 提前结束遍历_退出作用域就释放文件()
    {
        var file = Path.Combine(_dir.FullName, "SampleB.dll");
        File.Copy(Samples.B, file);
        using (var types = TypeScanner.Scan([file]))
        {
            foreach (var type in types)
            {
                Assert.Equal("SampleB.Beta", type.FullName);
                break;
            }
        }
        using var exclusive = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void 名册中的其他程序集只用来解析依赖()
    {
        Metadata.Scan([Path.GetDirectoryName(Samples.A)!]);
        // 其他测试释放的上下文可能还没回收，只检查本次扫描有没有装入新的运行时程序集。
        var before = AppDomain.CurrentDomain.GetAssemblies();
        using var types = TypeScanner.Scan([Samples.A]);
        var names = types.Select(type => type.FullName).ToArray();
        Assert.Contains("SampleA.Alpha", names);
        Assert.DoesNotContain("SampleB.Beta", names);
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies().Except(before),
            a => a.GetName().Name is "SampleA" or "SampleB");
    }

    [Theory]
    [InlineData("Other.dll", false)]
    [InlineData("BaseLibrary.dll", true)]
    public void 只作依赖的基类程序集_按名册解析并核对文件(string filename, bool replace)
    {
        var file = Path.Combine(_dir.FullName, filename);
        var target = Path.Combine(_dir.FullName, "Derived.dll");
        Type WriteBase()
        {
            var assembly = new PersistedAssemblyBuilder(new AssemblyName("BaseLibrary"), typeof(object).Assembly);
            var type = assembly.DefineDynamicModule("BaseLibrary").DefineType("Parent", TypeAttributes.Public);
            type.DefineDefaultConstructor(MethodAttributes.Public);
            var result = type.CreateType();
            assembly.Save(file);
            return result;
        }

        var parent = WriteBase();
        var derived = new PersistedAssemblyBuilder(new AssemblyName("Derived"), typeof(object).Assembly);
        derived.DefineDynamicModule("Derived").DefineType("Child", TypeAttributes.Public, parent).CreateType();
        derived.Save(target);
        Metadata.Scan([_dir.FullName]);
        if (replace)
        {
            File.Delete(file);
            WriteBase();
        }

        using var types = TypeScanner.Scan([target]);
        var child = Assert.Single(types);
        if (replace)
            Assert.Contains("changed since scan", Assert.ThrowsAny<Exception>(() => child.BaseType).ToString());
        else
            Assert.Equal("Parent", child.BaseType!.FullName);
    }

    [Fact]
    public void 汇总文件错误仍读取后续文件_默认立即抛错()
    {
        var missing = Path.Combine(_dir.FullName, "missing.dll");
        var broken = Path.Combine(_dir.FullName, "bad.dll");
        File.WriteAllText(broken, "invalid");
        var problems = new List<string>();
        using var types = TypeScanner.Scan([missing, broken, Samples.B], problems);
        Assert.Contains("SampleB.Beta", types.Select(t => t.FullName));
        Assert.Single(types.FindAll(t => t.Name == "Beta"));
        Assert.Collection(problems, p => Assert.Contains(missing, p), p => Assert.Contains(broken, p));
        Assert.Throws<FileNotFoundException>(() => TypeScanner.Scan([missing]));
    }

    [Fact]
    public void 使用方出错直接抛出且释放文件()
    {
        var file = Path.Combine(_dir.FullName, "SampleB.dll");
        File.Copy(Samples.B, file);
        void Read()
        {
            using var types = TypeScanner.Scan([file]);
            Assert.NotEmpty(types);
            throw new InvalidOperationException("consumer failed");
        }

        Assert.Throws<InvalidOperationException>(Read);
        using var exclusive = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 登记后同路径文件被替换_即便程序集改名也拒绝扫描(bool renamed)
    {
        var file = Path.Combine(_dir.FullName, "SampleC.dll");
        File.Copy(Samples.C, file);
        Metadata.Scan([_dir.FullName]);
        File.Copy(renamed ? Samples.B : Samples.Cv2, file, true);
        var error = Assert.Throws<Exception>(() => TypeScanner.Scan([file]));
        Assert.Contains("changed since scan", error.Message);
    }
}
