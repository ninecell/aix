using System.Reflection;
using System.Reflection.Emit;
using Xunit;

namespace Aix.Alc.Tests;

// 同一批声明分别按严格模式和逐项汇总模式读取，确认错误只影响对应的成员。
public sealed class AttributeQueryTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-attributes-");

    public void Dispose() => _dir.Delete(true);

    [Fact]
    public void 空集合和无匹配声明不要求特性程序集存在()
    {
        foreach (var files in new[] { Assemblies.FromFiles([]), Assemblies.FromFiles([Samples.B]) })
        {
            using var inspector = files.CreateTypeInspector();
            Assert.Empty(inspector.TypesWithAttribute<DeclarationTests.ProbeAttribute>());
            Assert.Empty(inspector.MethodsWithAttribute<DeclarationTests.ProbeAttribute>());
        }
    }

    [Fact]
    public void 非法重复特性默认抛出_汇总时同一成员不返回部分结果()
    {
        using var inspector = Sample(Obsolete());
        Assert.Throws<AmbiguousMatchException>(() => inspector.TypesWithAttribute<ObsoleteAttribute>());
        Assert.Throws<AmbiguousMatchException>(() => inspector.MethodsWithAttribute<ObsoleteAttribute>());
        var problems = new List<string>();
        var types = inspector.TypesWithAttribute<ObsoleteAttribute>(problems);
        var methods = inspector.MethodsWithAttribute<ObsoleteAttribute>(problems);
        Assert.Equal("Valid", Assert.Single(types).Type.Name);
        Assert.Equal("Good", Assert.Single(methods).Method.Name);
        Assert.Equal(["Invalid: duplicate ObsoleteAttribute", "Invalid.Bad: duplicate ObsoleteAttribute"], problems);
    }

    [Fact]
    public void 缺少其他特性依赖时保留有效声明_再次严格查询仍抛错()
    {
        // 只在生成的文件中引用 xunit.core，不将它加入检查器的解析范围。
        var missing = new CustomAttributeBuilder(typeof(FactAttribute).GetConstructor(Type.EmptyTypes)!, []);
        using var inspector = Sample(missing);
        var problems = new List<string>();
        var types = inspector.TypesWithAttribute<ObsoleteAttribute>(problems);
        var methods = inspector.MethodsWithAttribute<ObsoleteAttribute>(problems);
        Assert.Equal("Valid", Assert.Single(types).Type.Name);
        Assert.Equal("Good", Assert.Single(methods).Method.Name);
        Assert.Collection(problems,
            message => Assert.Contains("cannot read type 'Invalid' of 'Markers'", message),
            message => Assert.Contains("cannot read method 'Invalid.Bad' of 'Markers'", message));
        Assert.All(problems, message => Assert.Contains("xunit.core", message));
        Assert.Throws<FileNotFoundException>(() => inspector.TypesWithAttribute<ObsoleteAttribute>());
        Assert.Throws<FileNotFoundException>(() => inspector.MethodsWithAttribute<ObsoleteAttribute>());
    }

    // 先标注正确的目标特性，再添加重复或缺少依赖的特性。后续方法和类型必须仍然可见。
    private TypeInspector Sample(CustomAttributeBuilder extra)
    {
        var file = Path.Combine(_dir.FullName, "Markers.dll");
        var assembly = new PersistedAssemblyBuilder(new AssemblyName("Markers"), typeof(object).Assembly);
        var module = assembly.DefineDynamicModule("Markers");
        var invalid = module.DefineType("Invalid", TypeAttributes.Public);
        invalid.SetCustomAttribute(Obsolete());
        invalid.SetCustomAttribute(extra);
        Method("Bad").SetCustomAttribute(extra);
        Method("Good");
        invalid.CreateType();
        var valid = module.DefineType("Valid", TypeAttributes.Public);
        valid.SetCustomAttribute(Obsolete());
        valid.CreateType();
        assembly.Save(file);
        return Assemblies.FromFiles([file]).CreateTypeInspector();

        MethodBuilder Method(string name)
        {
            var method = invalid.DefineMethod(name, MethodAttributes.Public | MethodAttributes.Static,
                typeof(void), Type.EmptyTypes);
            method.SetCustomAttribute(Obsolete());
            method.GetILGenerator().Emit(OpCodes.Ret);
            return method;
        }
    }

    private static CustomAttributeBuilder Obsolete() =>
        new(typeof(ObsoleteAttribute).GetConstructor(Type.EmptyTypes)!, []);
}
