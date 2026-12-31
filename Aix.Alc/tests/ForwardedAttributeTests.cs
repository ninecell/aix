using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;
using Xunit;

namespace Aix.Alc.Tests;

// 运行时查询的是旧契约，检查器中的同名程序集可能已经把特性转发给另一份映像。
public sealed class ForwardedAttributeTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-forwarded-attributes-");
    private static readonly Type Marker = typeof(ForwardedMarkerAttribute);
    private static readonly AssemblyName Original = Marker.Assembly.GetName();

    public void Dispose() => _dir.Delete(true);

    [Fact]
    public void 旧契约转发后_同时找到本地定义和经旧名称引用的标注()
    {
        var target = Library("NewContract");
        var module = target.DefineDynamicModule("NewContract");
        var moved = DefineMarker(module);
        Mark(module, "Local", moved);
        Mark(module, "Indirect", Marker);
        var files = Assemblies.FromFiles([Save(target), Forward(Original, "Bridge"),
            Forward(new AssemblyName("Bridge"), "NewContract")]);
        foreach (var image in files) File.Delete(image.Dll);
        using var inspector = files.CreateTypeInspector(["NewContract"]);
        var expected = inspector.Resolve<ForwardedMarkerAttribute>();
        Assert.Equal("NewContract", expected.Assembly.GetName().Name);
        var types = inspector.TypesWithAttribute<ForwardedMarkerAttribute>();
        var methods = inspector.MethodsWithAttribute<ForwardedMarkerAttribute>();
        Assert.Equal(["Indirect", "Local"], types.Select(x => x.Type.Name).Order());
        Assert.Equal(["Indirect", "Local"], methods.Select(x => x.Method.Name).Order());
        Assert.All(types, x => Assert.Same(expected, x.Attribute.AttributeType));
        Assert.All(methods, x => Assert.Same(expected, x.Attribute.AttributeType));
    }

    [Fact]
    public void 同一入口映像在不同集合中按各自的转发目标匹配()
    {
        var target = Library("Target");
        var moved = DefineMarker(target.DefineDynamicModule("Target"));
        var plugin = Library("Plugin");
        Mark(plugin.DefineDynamicModule("Plugin"), "Direct", moved);
        var old = Assemblies.FromFiles([Marker.Assembly.Location, Save(target), Save(plugin)]);
        var next = old.Update([Forward(Original, "Target")]);
        Assert.Same(old.Find("Plugin"), next.Find("Plugin"));
        using var previous = old.CreateTypeInspector(["Plugin"]);
        using var current = next.CreateTypeInspector(["Plugin"]);
        Assert.Single(current.TypesWithAttribute<ForwardedMarkerAttribute>());
        Assert.Empty(previous.TypesWithAttribute<ForwardedMarkerAttribute>());
        Assert.Single(current.MethodsWithAttribute<ForwardedMarkerAttribute>());
        Assert.Empty(previous.MethodsWithAttribute<ForwardedMarkerAttribute>());
    }

    [Fact]
    public void 缺少真正的转发目标时不能把声明当成未命中()
    {
        var plugin = Library("Plugin");
        Mark(plugin.DefineDynamicModule("Plugin"), "Broken", Marker);
        var files = Assemblies.FromFiles([Save(plugin), Forward(Original, "Absent")]);
        using var inspector = files.CreateTypeInspector(["Plugin"]);
        var problems = new List<string>();
        Assert.Empty(inspector.TypesWithAttribute<ForwardedMarkerAttribute>(problems));
        Assert.Empty(inspector.MethodsWithAttribute<ForwardedMarkerAttribute>(problems));
        Assert.Equal(2, problems.Count);
        Assert.All(problems, text => Assert.Contains("Broken", text));
        Assert.Throws<FileNotFoundException>(() => inspector.TypesWithAttribute<ForwardedMarkerAttribute>());
    }

    [Fact]
    public async Task 同一类型循环转发在解析前拒绝_不导致进程退出()
    {
        // 即使以后误删循环检查，也不能让测试运行器本身因栈溢出退出。
        if (await TestProcess.Fork(this)) return;
        // 独立进程直接调用测试方法，不由 xUnit 释放测试类。
        using var test = this;
        var plugin = Library("Plugin");
        Mark(plugin.DefineDynamicModule("Plugin"), "Cycle", Marker);
        var files = Assemblies.FromFiles([Save(plugin), Forward(Original, "Bridge"),
            Forward(new AssemblyName("Bridge"), Assert.IsType<string>(Original.Name))]);
        using var inspector = files.CreateTypeInspector(["Plugin"]);
        var problems = new List<string>();
        Assert.Empty(inspector.TypesWithAttribute<ForwardedMarkerAttribute>(problems));
        Assert.Contains("Cycle", Assert.Single(problems));
        var error = Assert.Throws<BadImageFormatException>(() => inspector.Resolve<ForwardedMarkerAttribute>());
        Assert.Contains("Circular type forwarder", error.Message);
    }

    [Fact]
    public async Task 类型经默认框架程序集转回集合时也拒绝循环()
    {
        if (await TestProcess.Fork(this)) return;
        using var test = this;
        // .NET 10 的 System 将 DescriptionAttribute 转发到 System.ComponentModel.Primitives。
        var type = typeof(System.ComponentModel.DescriptionAttribute);
        var file = Forward(type.Assembly.GetName(), "System", type);
        using var inspector = Assemblies.FromFiles([file]).CreateTypeInspector();
        var error = Assert.Throws<BadImageFormatException>(() => inspector.Resolve(type));
        Assert.Contains("Circular type forwarder", error.Message);
    }

    [Fact]
    public void 旧契约中缺少目标类型时忽略其他库的同名声明_仍报告实际引用错误()
    {
        var older = new PersistedAssemblyBuilder(Original, typeof(object).Assembly);
        older.DefineDynamicModule("Older").DefineType("Unrelated", TypeAttributes.Public).CreateType();
        var other = Library("Other");
        var module = other.DefineDynamicModule("Other");
        Mark(module, "Wrong", DefineMarker(module));
        var plugin = Library("Plugin");
        Mark(plugin.DefineDynamicModule("Plugin"), "Broken", Marker);
        var files = Assemblies.FromFiles([Save(older), Save(other), Save(plugin)]);
        using var unrelated = files.CreateTypeInspector(["Other"]);
        Assert.Empty(unrelated.TypesWithAttribute<ForwardedMarkerAttribute>());
        Assert.Empty(unrelated.MethodsWithAttribute<ForwardedMarkerAttribute>());
        using var inspector = files.CreateTypeInspector();
        var problems = new List<string>();
        Assert.Empty(inspector.TypesWithAttribute<ForwardedMarkerAttribute>(problems));
        Assert.Contains("Broken", Assert.Single(problems));
        Assert.Throws<TypeLoadException>(() => inspector.MethodsWithAttribute<ForwardedMarkerAttribute>());
    }

    [Fact]
    public void 嵌套特性的外层类型不同_跳过同名声明上缺失的其他特性()
    {
        var plugin = Library("Plugin");
        var module = plugin.DefineDynamicModule("Plugin");
        Mark(module, "Unrelated", typeof(Decoy.MarkerAttribute), missing: true);
        Mark(module, "Actual", typeof(Wanted.MarkerAttribute));
        var files = Assemblies.FromFiles([Save(plugin), Marker.Assembly.Location]);
        using var inspector = files.CreateTypeInspector(["Plugin"]);
        var problems = new List<string>();
        Assert.Equal("Actual", Assert.Single(inspector.TypesWithAttribute<Wanted.MarkerAttribute>(problems)).Type.Name);
        Assert.Equal("Actual", Assert.Single(inspector.MethodsWithAttribute<Wanted.MarkerAttribute>(problems)).Method.Name);
        Assert.Empty(problems);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void 未部署目标契约时同名标注不能引入其他特性错误(bool local)
    {
        var library = Library("OtherContract");
        var module = library.DefineDynamicModule("OtherContract");
        var marker = DefineMarker(module);
        var plugin = Library("Plugin");
        Mark(local ? module : plugin.DefineDynamicModule("Plugin"), "Wrong", marker, missing: true);
        var contract = Save(library);
        var files = Assemblies.FromFiles(local ? [contract] : [contract, Save(plugin)]);
        using var inspector = files.CreateTypeInspector();
        Assert.Empty(inspector.TypesWithAttribute<ForwardedMarkerAttribute>());
        Assert.Empty(inspector.MethodsWithAttribute<ForwardedMarkerAttribute>());
    }

    [Fact]
    public void 本模块类型引用不应让整个文件回退到全量扫描()
    {
        var assembly = Library("LocalReference");
        var module = assembly.DefineDynamicModule("LocalReference");
        DefineMarker(module);
        var other = module.DefineType("Unrelated", TypeAttributes.Public);
        other.SetCustomAttribute(new CustomAttributeBuilder(Assert.Single(typeof(FactAttribute).GetConstructors()), []));
        other.CreateType();
        var metadata = assembly.GenerateMetadata(out var il, out var fields);
        var local = metadata.AddTypeReference(MetadataTokens.EntityHandle(TableIndex.Module, 1),
            metadata.GetOrAddString(Marker.Namespace ?? ""), metadata.GetOrAddString(Marker.Name));
        // .ctor() 的实例签名和无参数特性值；用 TypeRef 引用本模块中的定义。
        var ctor = metadata.AddMemberReference(local, metadata.GetOrAddString(".ctor"),
            metadata.GetOrAddBlob(new byte[] { 0x20, 0, 1 }));
        metadata.AddCustomAttribute(MetadataTokens.TypeDefinitionHandle(3), ctor,
            metadata.GetOrAddBlob(new byte[] { 1, 0, 0, 0 }));
        var file = SaveMetadata("LocalReference", metadata, il, fields);
        using var inspector = Assemblies.FromFiles([file, Marker.Assembly.Location]).CreateTypeInspector(["LocalReference"]);
        Assert.Empty(inspector.TypesWithAttribute<ForwardedMarkerAttribute>());
    }

    private sealed class GenericAttribute<T> : Attribute;

    [Generic<int>]
    private class GenericTarget
    {
        [Generic<string>]
        public void Different() { }

        [Generic<int>]
        public void Same() { }
    }

    [Fact]
    public void 泛型特性回退检查时仍区分不同实参()
    {
        using var inspector = Assemblies.Scan([AppContext.BaseDirectory]).CreateTypeInspector(["Aix.Alc.Tests"]);
        var match = Assert.Single(inspector.TypesWithAttribute<GenericAttribute<int>>());
        Assert.Same(inspector.Resolve<GenericTarget>(), match.Type);
        Assert.Equal("Same", Assert.Single(inspector.MethodsWithAttribute<GenericAttribute<int>>()).Method.Name);
    }

    private static class Wanted { public sealed class MarkerAttribute : Attribute; }
    private static class Decoy { public sealed class MarkerAttribute : Attribute; }

    private static PersistedAssemblyBuilder Library(string name) => new(new AssemblyName(name), typeof(object).Assembly);

    private string Save(PersistedAssemblyBuilder assembly)
    {
        var path = Path.Combine(_dir.FullName, assembly.GetName().Name + ".dll");
        assembly.Save(path);
        return path;
    }

    private static Type DefineMarker(ModuleBuilder module)
    {
        var type = module.DefineType(Assert.IsType<string>(Marker.FullName), TypeAttributes.Public, typeof(Attribute));
        type.DefineDefaultConstructor(MethodAttributes.Public);
        return type.CreateType();
    }

    // 同时标注一个类型和一个方法，确保两种查询遵守相同的规则。
    private static void Mark(ModuleBuilder module, string name, Type marker, bool missing = false)
    {
        var type = module.DefineType(name, TypeAttributes.Public);
        var method = type.DefineMethod(name, MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
        method.GetILGenerator().Emit(OpCodes.Ret);
        var attribute = new CustomAttributeBuilder(Assert.Single(marker.GetConstructors()), []);
        type.SetCustomAttribute(attribute);
        method.SetCustomAttribute(attribute);
        if (missing)
        {
            var extra = new CustomAttributeBuilder(Assert.Single(typeof(FactAttribute).GetConstructors()), []);
            type.SetCustomAttribute(extra);
            method.SetCustomAttribute(extra);
        }
        type.CreateType();
    }

    // 仅写入类型转发记录，不在运行时加载测试程序集的替代版本。
    private string Forward(AssemblyName source, string destination, Type? type = null)
    {
        type ??= Marker;
        var assembly = new PersistedAssemblyBuilder(source, typeof(object).Assembly);
        assembly.DefineDynamicModule(source.Name + ".dll");
        var metadata = assembly.GenerateMetadata(out var il, out var fields);
        var reference = metadata.AddAssemblyReference(metadata.GetOrAddString(destination), new Version(0, 0, 0, 0),
            default, default, default, default);
        const TypeAttributes forwarder = (TypeAttributes)0x00200000;
        metadata.AddExportedType(forwarder, metadata.GetOrAddString(type.Namespace ?? ""),
            metadata.GetOrAddString(type.Name), reference, 0);
        return SaveMetadata(Assert.IsType<string>(source.Name), metadata, il, fields);
    }

    private string SaveMetadata(string name, MetadataBuilder metadata, BlobBuilder il, BlobBuilder fields)
    {
        var pe = new ManagedPEBuilder(PEHeaderBuilder.CreateLibraryHeader(), new MetadataRootBuilder(metadata), il, fields);
        var bytes = new BlobBuilder();
        pe.Serialize(bytes);
        var path = Path.Combine(_dir.FullName, name + ".dll");
        File.WriteAllBytes(path, bytes.ToArray());
        return path;
    }
}

// 使用顶层类型，使测试能直接构造跨程序集转发记录。
public sealed class ForwardedMarkerAttribute : Attribute;
