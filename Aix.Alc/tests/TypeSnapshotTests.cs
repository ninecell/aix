using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using Xunit;

namespace Aix.Alc.Tests;

// 验证类型扫描的范围、依赖版本和扫描结果的有效期。
public class TypeSnapshotTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-types-");

    public TypeSnapshotTests()
    {
        Samples.RequireAll();
    }

    public void Dispose() => _dir.Delete(true);

    private string WritePartial()
    {
        // 主模块的元数据有效，直到 GetTypes 读取缺失的第二个模块时才会失败。
        var file = Path.Combine(_dir.FullName, "Partial.dll");
        var builder = new PersistedAssemblyBuilder(new AssemblyName("Partial"), typeof(object).Assembly);
        builder.DefineDynamicModule("Partial").DefineType("First", TypeAttributes.Public).CreateType();
        var metadata = builder.GenerateMetadata(out var il, out var fields);
        metadata.AddAssemblyFile(metadata.GetOrAddString("Absent.netmodule"), default, containsMetadata: true);
        var pe = new ManagedPEBuilder(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(metadata), il, fields);
        var bytes = new BlobBuilder();
        pe.Serialize(bytes);
        File.WriteAllBytes(file, bytes.ToArray());
        return file;
    }

    [Fact]
    public void 打开时不预读类型_立即扫描报告错误_汇总错误时只返回成功的目标()
    {
        var file = WritePartial();
        var assemblies = Assemblies.FromFiles([file, Samples.B]);
        using var lazy = assemblies.InspectTypes();
        Assert.Throws<FileNotFoundException>(() => lazy.Count);
        Assert.Throws<FileNotFoundException>(() => assemblies.ScanTypes());
        var problems = new List<string>();
        using var partial = assemblies.ScanTypes([file, Samples.B], problems);
        Assert.Contains(file, Assert.Single(problems));
        Assert.Contains("Absent.netmodule", problems[0]);
        Assert.Equal("SampleB.Beta", Assert.Single(partial).FullName);
        problems.Clear();
        using var all = assemblies.ScanTypes(null, problems);
        Assert.Single(problems);
        Assert.Equal("SampleB.Beta", Assert.Single(all).FullName);
    }

    [Fact]
    public void 候选文件读取失败后仍能查到其他声明_不污染严格查询()
    {
        var file = WritePartial();
        var assemblies = Assemblies.FromFiles([file, typeof(DeclarationTests).Assembly.Location]);
        using var types = assemblies.InspectTypes();
        var problems = new List<string>();
        var candidates = types.CandidateTypes<DeclarationTests.ProbeAttribute>(problems);
        Assert.Contains("Absent.netmodule", Assert.Single(problems));
        Assert.Contains(candidates, type => type.Name == "Source");
        Assert.Throws<FileNotFoundException>(() => types.Count);
    }

    [Fact]
    public void 依赖先按名称解析_再按声明和下标读取仍是同一类型()
    {
        var file = typeof(DeclarationTests).Assembly.Location;
        var assemblies = Assemblies.FromFiles([Samples.A, file, Samples.B]);
        using var snapshot = assemblies.InspectTypes();
        var expected = snapshot.Resolve<DeclarationTests.ProbeAttribute>();
        var before = Assert.Single(snapshot.TypesWithAttribute<DeclarationTests.ProbeAttribute>());
        Assert.Same(expected, before.Attribute.AttributeType);
        Assert.Same(expected, Assert.Single(snapshot, type => type.FullName == expected.FullName));
        Assert.Same(before.Type, Assert.Single(snapshot.TypesWithAttribute<DeclarationTests.ProbeAttribute>()).Type);
        Assert.Equal(file, snapshot.SourceFile(expected));
    }

    [Fact]
    public void 指定空目标仍可按名称解析_解析不会扩大类型查询范围()
    {
        var assemblies = Assemblies.FromFiles([typeof(DeclarationTests).Assembly.Location]);
        using var snapshot = assemblies.ScanTypes([]);
        var attribute = snapshot.Resolve<DeclarationTests.ProbeAttribute>();
        Assert.Equal(typeof(DeclarationTests).Assembly.Location, snapshot.SourceFile(attribute));
        Assert.Empty(snapshot.TypesWithAttribute<DeclarationTests.ProbeAttribute>());
        Assert.Empty(snapshot);
    }

    [Fact]
    public void 省略文件时扫描整个集合_空集合不表示全量()
    {
        var assemblies = Assemblies.Scan([Path.GetDirectoryName(Samples.A)!]);
        using var all = assemblies.ScanTypes();
        using var empty = assemblies.ScanTypes([]);
        Assert.Empty(empty);
        Assert.Equal(["SampleA.Alpha", "SampleB.Beta"], all.Select(t => t.FullName).Order());
    }

    [Fact]
    public void 同一快照可重复筛选_修改结果不影响后续查询()
    {
        string[] targets = [Samples.B, Samples.A];
        using var types = Assemblies.FromFiles(targets).ScanTypes(targets);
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
        using var types = Assemblies.FromFiles([Samples.B]).ScanTypes([Samples.B], problems);
        Assert.Throws<ArgumentNullException>(() => types.FindAll(null!));
        Assert.Throws<InvalidOperationException>(() => types.FindAll(_ => throw new InvalidOperationException()));
        Assert.Empty(problems);
        Assert.Single(types);
    }

    [Fact]
    public void 同一快照内类型一致_不同快照之间独立()
    {
        var file = typeof(AssemblyImage).Assembly.Location;
        var assemblies = Assemblies.FromFiles([file]);
        using var first = assemblies.ScanTypes([file, Path.Combine(Path.GetDirectoryName(file)!, ".", Path.GetFileName(file))]);
        using var second = assemblies.ScanTypes();
        var type = first.Resolve<AssemblyImage>();
        Assert.NotSame(typeof(AssemblyImage), type);
        Assert.Same(type, first.Resolve(typeof(AssemblyImage)));
        Assert.Single(first, t => t == type);
        Assert.NotEqual(type, second.Resolve<AssemblyImage>());
        Assert.Equal(file, first.SourceFile(type));
        Assert.Throws<ArgumentException>(() => second.SourceFile(type));
        Assert.False(first.Resolve<IDisposable>().IsAssignableFrom(second.Resolve<TypeSnapshot>()));
        Assert.True(second.Resolve<IDisposable>().IsAssignableFrom(second.Resolve<TypeSnapshot>()));
        first.Dispose();
        Assert.Throws<ObjectDisposedException>(() => first.Resolve<AssemblyImage>());
        Assert.Throws<ObjectDisposedException>(() => first.SourceFile(type));
        Assert.Throws<ObjectDisposedException>(() => first.Count);
        Assert.Throws<ObjectDisposedException>(() => first[0]);
        Assert.Throws<ObjectDisposedException>(() => first.FindAll(_ => true));
        Assert.Contains(second.Resolve<AssemblyImage>(), second);
    }

    [Fact]
    public void 快照释放后_已经取得的枚举器也不能再返回类型()
    {
        using var types = Assemblies.FromFiles([typeof(AssemblyImage).Assembly.Location]).ScanTypes();
        using var enumerator = types.GetEnumerator();
        Assert.True(enumerator.MoveNext());
        types.Dispose();
        Assert.Throws<ObjectDisposedException>(() => enumerator.Current);
        Assert.Throws<ObjectDisposedException>(() => enumerator.MoveNext());
    }

    [Fact]
    public void 扫描中途发现未登记目标时立即失败_原文件可独占打开()
    {
        var file = Path.Combine(_dir.FullName, "SampleB.dll");
        File.Copy(Samples.B, file);
        var missing = Path.Combine(_dir.FullName, "missing.dll");
        var assemblies = Assemblies.FromFiles([file]);
        Assert.Throws<FileLoadException>(() => assemblies.ScanTypes([file, missing]));
        Assert.Throws<FileNotFoundException>(() => Assemblies.FromFiles([file, missing]));
        using var exclusive = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void 提前结束遍历_退出作用域后快照失效且文件可独占打开()
    {
        var file = Path.Combine(_dir.FullName, "SampleB.dll");
        File.Copy(Samples.B, file);
        var types = Assemblies.FromFiles([file]).ScanTypes();
        using (types)
        {
            foreach (var type in types)
            {
                Assert.Equal("SampleB.Beta", type.FullName);
                break;
            }
        }
        Assert.Throws<ObjectDisposedException>(() => types.Count);
        using var exclusive = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void 集合中的其他程序集只用来解析依赖()
    {
        var assemblies = Assemblies.Scan([Path.GetDirectoryName(Samples.A)!]);
        // 其他测试留下的环境可能尚未回收，因此只检查这次扫描新增的程序集。
        var before = AppDomain.CurrentDomain.GetAssemblies();
        using var types = assemblies.ScanTypes([Samples.A]);
        var names = types.Select(type => type.FullName).ToArray();
        Assert.Contains("SampleA.Alpha", names);
        Assert.DoesNotContain("SampleB.Beta", names);
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies().Except(before),
            a => a.GetName().Name is "SampleA" or "SampleB");
    }

    [Theory]
    [InlineData("Other.dll", false)]
    [InlineData("BaseLibrary.dll", true)]
    public void 基类文件替换或删除_延迟解析仍按指定集合的内部名称读取(string filename, bool replace)
    {
        var file = Path.Combine(_dir.FullName, filename);
        var target = Path.Combine(_dir.FullName, "Derived.dll");
        var parent = WriteBase(file, "Parent");
        var derived = new PersistedAssemblyBuilder(new AssemblyName("Derived"), typeof(object).Assembly);
        derived.DefineDynamicModule("Derived").DefineType("Child", TypeAttributes.Public, parent).CreateType();
        derived.Save(target);
        var registry = Assemblies.FromFiles([target, file]);
        File.Delete(target);
        File.Delete(file);
        if (replace) WriteBase(file, "Replacement");

        using var types = registry.ScanTypes([target]);
        if (replace)
        {
            using var updated = registry.Update([file]).ScanTypes([file]);
            Assert.Equal("Replacement", Assert.Single(updated).FullName);
        }
        var child = Assert.Single(types);
        var baseType = Assert.IsAssignableFrom<Type>(child.BaseType);
        Assert.Equal("Parent", baseType.FullName);
        Assert.Equal(file, types.SourceFile(baseType));
        Assert.Equal(target, types.SourceFile(child));
    }

    // 生成含有指定基类的程序集，返回基类以便构造派生类型。
    private static Type WriteBase(string file, string name)
    {
        var assembly = new PersistedAssemblyBuilder(new AssemblyName("BaseLibrary"), typeof(object).Assembly);
        var type = assembly.DefineDynamicModule("BaseLibrary").DefineType(name, TypeAttributes.Public);
        type.DefineDefaultConstructor(MethodAttributes.Public);
        var result = type.CreateType();
        assembly.Save(file);
        return result;
    }

    [Fact]
    public void 汇总未登记目标后继续读取_缺失或损坏的文件在创建集合时拒绝()
    {
        var missing = Path.Combine(_dir.FullName, "missing.dll");
        var broken = Path.Combine(_dir.FullName, "bad.dll");
        File.WriteAllText(broken, "invalid");
        var problems = new List<string>();
        var assemblies = Assemblies.FromFiles([Samples.B]);
        using var types = assemblies.ScanTypes([missing, broken, Samples.B], problems);
        Assert.Contains("SampleB.Beta", types.Select(t => t.FullName));
        Assert.Single(types.FindAll(t => t.Name == "Beta"));
        Assert.Collection(problems, p => Assert.Contains(missing, p), p => Assert.Contains(broken, p));
        Assert.Throws<FileLoadException>(() => assemblies.ScanTypes([missing]));
        Assert.Throws<FileNotFoundException>(() => Assemblies.FromFiles([missing]));
        Assert.Throws<BadImageFormatException>(() => Assemblies.FromFiles([broken]));
    }

    [Fact]
    public void 使用方出错直接抛出且释放文件()
    {
        var file = Path.Combine(_dir.FullName, "SampleB.dll");
        File.Copy(Samples.B, file);
        var types = Assemblies.FromFiles([file]).ScanTypes();
        void Read()
        {
            using var snapshot = types;
            Assert.NotEmpty(types);
            throw new InvalidOperationException("consumer failed");
        }

        Assert.Throws<InvalidOperationException>(Read);
        Assert.Throws<ObjectDisposedException>(() => types.Count);
        using var exclusive = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 登记后同路径文件被替换_即便程序集改名也只扫描原内容(bool renamed)
    {
        var file = Path.Combine(_dir.FullName, "SampleC.dll");
        File.Copy(Samples.C, file);
        var assemblies = Assemblies.Scan([_dir.FullName]);
        var original = Assert.Single(assemblies);
        File.Copy(renamed ? Samples.B : Samples.Cv2, file, true);
        using var types = assemblies.ScanTypes([file]);
        Assert.NotEmpty(types);
        Assert.All(types, type =>
        {
            Assert.Equal(original.Mvid, type.Module.ModuleVersionId);
            Assert.Equal(file, types.SourceFile(type));
        });
    }

    [Fact]
    public void 指定快照不从磁盘补回已删除的入口_重新读取文件建立新集合仍可扫描()
    {
        var file = Path.Combine(_dir.FullName, "SampleB.dll");
        File.Copy(Samples.B, file);
        var next = Assemblies.FromFiles([file]).Update([], ["SampleB"]);
        Assert.Throws<FileLoadException>(() => next.ScanTypes([file]));
        using var types = Assemblies.FromFiles([file]).ScanTypes();
        Assert.Equal("SampleB.Beta", Assert.Single(types).FullName);
    }

    [Fact]
    public void 保留已释放的快照也能回收已读取的映像和类型()
    {
        var (snapshot, image, type) = ReadAndDispose();
        for (var i = 0; i < 10 && (image.IsAlive || type.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(image.IsAlive);
        Assert.False(type.IsAlive);
        GC.KeepAlive(snapshot);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (TypeSnapshot, WeakReference, WeakReference) ReadAndDispose()
    {
        var assemblies = Assemblies.FromFiles([Samples.B]);
        using var snapshot = assemblies.InspectTypes();
        var type = Assert.Single(snapshot);
        return (snapshot, new WeakReference(assemblies.Find("SampleB")), new WeakReference(type));
    }

    [Fact]
    public void 释放快照后保留扫描结果不会留住无关的文件内容()
    {
        var (types, unused) = Inspect();
        for (var i = 0; i < 10 && unused.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(unused.IsAlive);
        GC.KeepAlive(types);
    }

    // 释放扫描结果后保留类型数组，用弱引用检查无关的程序集内容能否回收。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Type[], WeakReference) Inspect()
    {
        var registry = Assemblies.FromFiles([Samples.B, Samples.C]);
        using var snapshot = registry.ScanTypes([Samples.B]);
        return (snapshot.FindAll(_ => true), new WeakReference(registry.Get("SampleC")));
    }

    [Fact]
    public void 指定集合全量扫描_原文件删除后仍可读取类型及来源()
    {
        var file = Path.Combine(_dir.FullName, "renamed.dll");
        File.Copy(Samples.B, file);
        var registry = Assemblies.FromFiles([file]);
        File.Delete(file);
        using var types = registry.ScanTypes();
        var beta = Assert.Single(types);
        Assert.Equal("SampleB.Beta", beta.FullName);
        Assert.Equal(file, types.SourceFile(beta));
    }
}
