using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using System.Runtime.CompilerServices;
using Xunit;

namespace Aix.Alc.Tests;

// 验证类型扫描的范围、依赖版本和扫描结果的有效期。
public class TypeInspectorTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-types-");

    public TypeInspectorTests()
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
    public void 创建不预读类型_显式扫描和首次获取列表都会报告错误()
    {
        var file = WritePartial();
        var assemblies = Assemblies.FromFiles([file, Samples.B]);
        using var all = assemblies.CreateTypeInspector();
        var error = Assert.Throws<FileNotFoundException>(all.Scan);
        Assert.Contains("Absent.netmodule", error.Message);
        Assert.Throws<FileNotFoundException>(() => all.Types);
        using var partial = assemblies.CreateTypeInspector(["Partial"]);
        Assert.Throws<FileNotFoundException>(() => partial.Types);
        using var valid = assemblies.CreateTypeInspector(["SampleB"]);
        valid.Scan();
        Assert.Equal("SampleB.Beta", Assert.Single(valid.Types).FullName);
    }

    [Fact]
    public void 候选文件读取失败后仍能查到其他声明_不污染严格查询()
    {
        var file = WritePartial();
        var assemblies = Assemblies.FromFiles([file, typeof(DeclarationTests).Assembly.Location]);
        using var inspector = assemblies.CreateTypeInspector(["Partial", "Aix.Alc.Tests"]);
        var problems = new List<string>();
        var matches = inspector.TypesWithAttribute<DeclarationTests.ProbeAttribute>(problems);
        Assert.Contains("Absent.netmodule", Assert.Single(problems));
        Assert.Contains(file, problems[0]);
        var (type, attribute) = Assert.Single(matches);
        Assert.Equal("Source", type.Name);
        Assert.Same(inspector.Resolve<DeclarationTests.ProbeAttribute>(), attribute.AttributeType);
        problems.Clear();
        Assert.Equal(2, inspector.MethodsWithAttribute<DeclarationTests.ProbeAttribute>(problems).Count);
        Assert.Contains("Absent.netmodule", Assert.Single(problems));
        Assert.Throws<FileNotFoundException>(() => inspector.Types.Count);
    }

    [Fact]
    public void 依赖先按名称解析_再按声明和下标读取仍是同一类型()
    {
        var file = typeof(DeclarationTests).Assembly.Location;
        var assemblies = Assemblies.FromFiles([Samples.A, file, Samples.B]);
        using var inspector = assemblies.CreateTypeInspector();
        var expected = inspector.Resolve<DeclarationTests.ProbeAttribute>();
        var before = Assert.Single(inspector.TypesWithAttribute<DeclarationTests.ProbeAttribute>());
        Assert.Same(expected, before.Attribute.AttributeType);
        Assert.Same(expected, Assert.Single(inspector.Types, type => type.FullName == expected.FullName));
        Assert.Same(before.Type, Assert.Single(inspector.TypesWithAttribute<DeclarationTests.ProbeAttribute>()).Type);
        Assert.Equal(file, inspector.SourceFile(expected));
    }

    [Fact]
    public void 指定空目标仍可按名称解析_解析不会扩大类型查询范围()
    {
        var assemblies = Assemblies.FromFiles([typeof(DeclarationTests).Assembly.Location]);
        using var inspector = assemblies.CreateTypeInspector([]);
        var attribute = inspector.Resolve<DeclarationTests.ProbeAttribute>();
        Assert.Equal(typeof(DeclarationTests).Assembly.Location, inspector.SourceFile(attribute));
        Assert.Empty(inspector.TypesWithAttribute<DeclarationTests.ProbeAttribute>());
        Assert.Empty(inspector.Types);
    }

    [Fact]
    public void 省略名称时扫描整个集合_空集合不表示全量()
    {
        var assemblies = Assemblies.Scan([Path.GetDirectoryName(Samples.A)!]);
        using var all = assemblies.CreateTypeInspector();
        using var empty = assemblies.CreateTypeInspector([]);
        Assert.Empty(empty.Types);
        Assert.Equal(["SampleA.Alpha", "SampleB.Beta"], all.Types.Select(t => t.FullName).Order());
    }

    [Fact]
    public void 同一检查器可重复筛选_修改结果不影响后续查询()
    {
        var assemblies = Assemblies.FromFiles([Samples.A, Samples.B]);
        string[] targets = ["sampleb", "SampleA", "SampleB"];
        using var inspector = assemblies.CreateTypeInspector(targets);
        targets[0] = "SampleA";
        inspector.Scan();
        var found = inspector.FindAll(t => t.Name == "Beta");
        var beta = Assert.Single(found);
        Assert.Equal(["Beta", "Alpha"], inspector.Types.Select(t => t.Name));
        found[0] = inspector.Types[1];
        Assert.Same(beta, Assert.Single(inspector.FindAll(t => t.Name == "Beta")));
        Assert.Empty(inspector.FindAll(_ => false));
    }

    [Fact]
    public void 筛选异常直接抛出_失败后可继续查询()
    {
        using var inspector = Assemblies.FromFiles([Samples.B]).CreateTypeInspector(["SampleB"]);
        Assert.Throws<ArgumentNullException>(() => inspector.FindAll(null!));
        Assert.Throws<InvalidOperationException>(() => inspector.FindAll(_ => throw new InvalidOperationException()));
        Assert.Single(inspector.FindAll(_ => true));
    }

    [Fact]
    public void 同一检查器内类型一致_不同检查器之间独立()
    {
        var file = typeof(AssemblyImage).Assembly.Location;
        var assemblies = Assemblies.FromFiles([file]);
        using var first = assemblies.CreateTypeInspector(["Aix.Alc", "aix.alc"]);
        using var second = assemblies.CreateTypeInspector();
        var type = first.Resolve<AssemblyImage>();
        Assert.NotSame(typeof(AssemblyImage), type);
        Assert.Same(type, first.Resolve(typeof(AssemblyImage)));
        Assert.Single(first.Types, t => t == type);
        Assert.NotEqual(type, second.Resolve<AssemblyImage>());
        Assert.Equal(file, first.SourceFile(type));
        Assert.Throws<ArgumentException>(() => second.SourceFile(type));
        Assert.False(first.Resolve<IDisposable>().IsAssignableFrom(second.Resolve<TypeInspector>()));
        Assert.True(second.Resolve<IDisposable>().IsAssignableFrom(second.Resolve<TypeInspector>()));
        first.Dispose();
        Assert.Throws<ObjectDisposedException>(() => first.Resolve<AssemblyImage>());
        Assert.Throws<ObjectDisposedException>(() => first.SourceFile(type));
        Assert.Throws<ObjectDisposedException>(() => first.Types.Count);
        Assert.Throws<ObjectDisposedException>(() => first.Types[0]);
        Assert.Throws<ObjectDisposedException>(() => first.FindAll(_ => true));
        Assert.Contains(second.Resolve<AssemblyImage>(), second.Types);
    }

    [Fact]
    public void 检查器释放后_已经取得的枚举器也不能再返回类型()
    {
        using var inspector = Assemblies.FromFiles([typeof(AssemblyImage).Assembly.Location]).CreateTypeInspector();
        var list = inspector.Types;
        Assert.Same(list, inspector.Types);
        using var enumerator = list.GetEnumerator();
        Assert.True(enumerator.MoveNext());
        inspector.Dispose();
        Assert.Throws<ObjectDisposedException>(() => list.Count);
        Assert.Throws<ObjectDisposedException>(() => list[0]);
        Assert.Throws<ObjectDisposedException>(() => list.GetEnumerator());
        Assert.Throws<ObjectDisposedException>(inspector.Scan);
        Assert.Throws<ObjectDisposedException>(() => enumerator.Current);
        Assert.Throws<ObjectDisposedException>(() => enumerator.MoveNext());
    }

    [Fact]
    public void 指定未登记的名称时创建立即失败_原文件可独占打开()
    {
        var file = Path.Combine(_dir.FullName, "SampleB.dll");
        File.Copy(Samples.B, file);
        var missing = Path.Combine(_dir.FullName, "missing.dll");
        var assemblies = Assemblies.FromFiles([file]);
        Assert.Throws<FileLoadException>(() => assemblies.CreateTypeInspector(["SampleB", "Missing"]));
        Assert.Throws<FileNotFoundException>(() => Assemblies.FromFiles([file, missing]));
        using var exclusive = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void 提前结束遍历_退出作用域后检查器失效且文件可独占打开()
    {
        var file = Path.Combine(_dir.FullName, "SampleB.dll");
        File.Copy(Samples.B, file);
        var inspector = Assemblies.FromFiles([file]).CreateTypeInspector();
        using (inspector)
        {
            foreach (var type in inspector.Types)
            {
                Assert.Equal("SampleB.Beta", type.FullName);
                break;
            }
        }
        Assert.Throws<ObjectDisposedException>(() => inspector.Types.Count);
        using var exclusive = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public void 集合中的其他程序集只用来解析依赖()
    {
        var assemblies = Assemblies.Scan([Path.GetDirectoryName(Samples.A)!]);
        // 其他测试留下的环境可能尚未回收，因此只检查这次扫描新增的程序集。
        var before = AppDomain.CurrentDomain.GetAssemblies();
        using var inspector = assemblies.CreateTypeInspector(["SampleA"]);
        var names = inspector.Types.Select(type => type.FullName).ToArray();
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

        using var inspector = registry.CreateTypeInspector(["Derived"]);
        if (replace)
        {
            using var updated = registry.Update([file]).CreateTypeInspector(["BaseLibrary"]);
            Assert.Equal("Replacement", Assert.Single(updated.Types).FullName);
        }
        var child = Assert.Single(inspector.Types);
        var baseType = Assert.IsAssignableFrom<Type>(child.BaseType);
        Assert.Equal("Parent", baseType.FullName);
        Assert.Equal(file, inspector.SourceFile(baseType));
        Assert.Equal(target, inspector.SourceFile(child));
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
    public void 检查范围只接受已登记的简单名_文件错误由集合读取时报告()
    {
        var missing = Path.Combine(_dir.FullName, "missing.dll");
        var broken = Path.Combine(_dir.FullName, "bad.dll");
        File.WriteAllText(broken, "invalid");
        var assemblies = Assemblies.FromFiles([Samples.B]);
        Assert.Throws<ArgumentNullException>(() => assemblies.CreateTypeInspector(null!));
        Assert.Throws<ArgumentException>(() => assemblies.CreateTypeInspector([" "]));
        Assert.Throws<FileLoadException>(() => assemblies.CreateTypeInspector([Samples.B]));
        Assert.Throws<FileLoadException>(() => assemblies.CreateTypeInspector(["SampleB.dll"]));
        Assert.Throws<FileNotFoundException>(() => Assemblies.FromFiles([missing]));
        Assert.Throws<BadImageFormatException>(() => Assemblies.FromFiles([broken]));
    }

    [Fact]
    public void 使用方出错直接抛出且释放文件()
    {
        var file = Path.Combine(_dir.FullName, "SampleB.dll");
        File.Copy(Samples.B, file);
        var inspector = Assemblies.FromFiles([file]).CreateTypeInspector();
        void Read()
        {
            using (inspector)
            {
                Assert.NotEmpty(inspector.Types);
                throw new InvalidOperationException("consumer failed");
            }
        }

        Assert.Throws<InvalidOperationException>(Read);
        Assert.Throws<ObjectDisposedException>(() => inspector.Types.Count);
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
        using var inspector = assemblies.CreateTypeInspector(["SampleC"]);
        Assert.NotEmpty(inspector.Types);
        Assert.All(inspector.Types, type =>
        {
            Assert.Equal(original.Mvid, type.Module.ModuleVersionId);
            Assert.Equal(file, inspector.SourceFile(type));
        });
    }

    [Fact]
    public void 检查器不从磁盘补回已删除的入口_重新读取文件建立新集合仍可扫描()
    {
        var file = Path.Combine(_dir.FullName, "SampleB.dll");
        File.Copy(Samples.B, file);
        var next = Assemblies.FromFiles([file]).Update([], ["SampleB"]);
        Assert.Throws<FileLoadException>(() => next.CreateTypeInspector(["SampleB"]));
        using var inspector = Assemblies.FromFiles([file]).CreateTypeInspector();
        Assert.Equal("SampleB.Beta", Assert.Single(inspector.Types).FullName);
    }

    [Fact]
    public void 释放后保留列表和枚举器也能回收已读取的映像和类型()
    {
        var (list, enumerator, image, type) = ReadAndDispose();
        for (var i = 0; i < 10 && (image.IsAlive || type.IsAlive); i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(image.IsAlive);
        Assert.False(type.IsAlive);
        GC.KeepAlive(list);
        GC.KeepAlive(enumerator);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (IReadOnlyList<Type>, IEnumerator<Type>, WeakReference, WeakReference) ReadAndDispose()
    {
        var assemblies = Assemblies.FromFiles([Samples.B]);
        using var inspector = assemblies.CreateTypeInspector();
        var list = inspector.Types;
        var enumerator = list.GetEnumerator();
        Assert.True(enumerator.MoveNext());
        return (list, enumerator, new WeakReference(assemblies.Find("SampleB")), new WeakReference(enumerator.Current));
    }

    [Fact]
    public void 释放检查器后保留扫描结果不会留住无关的文件内容()
    {
        var (found, unused) = Inspect();
        for (var i = 0; i < 10 && unused.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(unused.IsAlive);
        GC.KeepAlive(found);
    }

    // 释放扫描结果后保留类型数组，用弱引用检查无关的程序集内容能否回收。
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (Type[], WeakReference) Inspect()
    {
        var registry = Assemblies.FromFiles([Samples.B, Samples.C]);
        using var inspector = registry.CreateTypeInspector(["SampleB"]);
        return (inspector.FindAll(_ => true), new WeakReference(registry.Get("SampleC")));
    }

    [Fact]
    public void 指定集合全量扫描_原文件删除后仍可读取类型及来源()
    {
        var file = Path.Combine(_dir.FullName, "renamed.dll");
        File.Copy(Samples.B, file);
        var registry = Assemblies.FromFiles([file]);
        File.Delete(file);
        using var inspector = registry.CreateTypeInspector();
        var beta = Assert.Single(inspector.Types);
        Assert.Equal("SampleB.Beta", beta.FullName);
        Assert.Equal(file, inspector.SourceFile(beta));
    }
}
