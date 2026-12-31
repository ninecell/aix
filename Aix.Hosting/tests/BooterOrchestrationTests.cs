using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Aix.Alc;
using Aix.Hosting.Booting;
using Aix.Hosting.Orchestration;
using Xunit;

namespace Aix.Hosting.Tests;

using Orchestration = Aix.Hosting.Orchestration.Orchestration;

// 验证编排入口的元数据筛选、签名检查和运行时定位。
public sealed class BooterOrchestrationTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-orchestrator-");

    public void Dispose() => _dir.Delete(true);

    public enum Shape { Valid, Unmarked, Private, Instance, GenericMethod, GenericClass, NoArgs, ExtraArg, WrongType, ByRef, ReturnsValue, AsyncVoid }

    // 生成包含指定编排方法的示例程序集，返回程序集文件路径。
    private string Sample(string className, params (string Name, string NodeType, Shape Shape)[] methods)
    {
        var name = $"Sample{Guid.NewGuid():N}";
        var assembly = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
        var module = assembly.DefineDynamicModule(name);
        var type = module.DefineType(className, TypeAttributes.Public);
        if (methods.Any(m => m.Shape == Shape.GenericClass)) type.DefineGenericParameters("T");
        type.DefineDefaultConstructor(MethodAttributes.Private);
        foreach (var (method, nodeType, shape) in methods) Define(type, method, nodeType, shape);
        type.CreateType();
        var file = Path.Combine(_dir.FullName, name + ".dll");
        assembly.Save(file);
        return file;
    }

    // 按测试场景改变编排方法的修饰符、参数或返回类型。
    private static void Define(TypeBuilder type, string name, string nodeType, Shape shape)
    {
        var flags = shape == Shape.Private ? MethodAttributes.Private : MethodAttributes.Public;
        if (shape != Shape.Instance) flags |= MethodAttributes.Static;
        Type[] parameters = shape switch
        {
            Shape.NoArgs => [],
            Shape.ExtraArg => [typeof(Orchestration), typeof(int)],
            Shape.WrongType => [typeof(object)],
            Shape.ByRef => [typeof(Orchestration).MakeByRefType()],
            _ => [typeof(Orchestration)]
        };
        var result = shape == Shape.ReturnsValue ? typeof(Orchestration) : typeof(void);
        var method = type.DefineMethod(name, flags, result, parameters);
        if (shape == Shape.GenericMethod) method.DefineGenericParameters("T");
        // 两个特性都提供对应的单参数公共构造函数。
        if (shape != Shape.Unmarked)
            method.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(OrchestratorAttribute).GetConstructor([typeof(string)])!, [nodeType]));
        if (shape == Shape.AsyncVoid)
            method.SetCustomAttribute(new CustomAttributeBuilder(
                typeof(AsyncStateMachineAttribute).GetConstructor([typeof(Type)])!, [typeof(object)]));
        var il = method.GetILGenerator();
        if (shape == Shape.ReturnsValue) il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Ret);
    }

    // 测试通过此委托按节点类型查找编排入口，无需启动节点。
    // 说明：返回入口所在的程序集名和方法标识。
    private delegate (string AssemblyName, int MethodToken) Lookup(TypeInspector inspector, string nodeType);

    // 绑定 Booter 的私有查找方法，确保测试和节点启动使用相同的匹配规则。
    private static readonly Lookup FindOrchestrator = typeof(Booter)
        .GetMethod("FindOrchestrator", BindingFlags.NonPublic | BindingFlags.Static)?
        .CreateDelegate<Lookup>() ?? throw new MissingMethodException(nameof(Booter), "FindOrchestrator");

    // 从指定文件中查找编排入口，扫描结束后只保留程序集名和方法标识。
    private static (string AssemblyName, int MethodToken) Find(string nodeType, params string[] files)
    {
        var assemblies = Assemblies.FromFiles([.. files, typeof(OrchestratorAttribute).Assembly.Location]);
        using var inspector = assemblies.CreateTypeInspector();
        return FindOrchestrator(inspector, nodeType);
    }

    [Fact]
    public void 同一类型可编排多种节点_忽略大小写_仅扫描元数据()
    {
        var file = Sample("Game.Boot", ("Start", "game", Shape.Valid), ("Login", "login", Shape.Valid));
        var assemblies = Assemblies.FromFiles([file, typeof(OrchestratorAttribute).Assembly.Location]);
        var name = Assert.IsType<AssemblyImage>(assemblies.GetByFile(file)).Identity.Name;
        using var inspector = assemblies.CreateTypeInspector([name, name]);
        var game = FindOrchestrator(inspector, "GAME");
        var login = FindOrchestrator(inspector, "Login");
        Assert.Equal(Path.GetFileNameWithoutExtension(file), game.AssemblyName);
        Assert.NotEqual(game.MethodToken, login.MethodToken);
        Assert.Equal(game, FindOrchestrator(inspector, "game"));
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == game.AssemblyName);
    }

    [Fact]
    public void 不同程序集按类型选取入口_删除文件后仍能从原集合定位方法()
    {
        var file = Sample("Game.Boot", ("Configure", "game", Shape.Valid));
        var other = Sample("Other.Boot", ("Other", "login", Shape.Valid));
        var hosting = typeof(OrchestratorAttribute).Assembly;
        var assemblies = Assemblies.FromFiles([file, other, hosting.Location]);
        File.Delete(file);
        File.Delete(other);
        var firstName = Assert.IsType<AssemblyImage>(assemblies.GetByFile(file)).Identity.Name;
        var secondName = Assert.IsType<AssemblyImage>(assemblies.GetByFile(other)).Identity.Name;
        using var inspector = assemblies.CreateTypeInspector([firstName, secondName]);
        var first = FindOrchestrator(inspector, "game");
        var second = FindOrchestrator(inspector, "login");
        Assert.NotEqual(first.AssemblyName, second.AssemblyName);
        using var context = assemblies.CreateContext("test", first.AssemblyName, AssemblyExport.FromDefault(hosting));
        var assembly = context.Require(first.AssemblyName);
        var method = Assert.IsAssignableFrom<MethodInfo>(assembly.ManifestModule.ResolveMethod(first.MethodToken));
        Assert.Equal("Configure", method.Name);
        method.CreateDelegate<Action<Orchestration>>()(new Orchestration());
    }

    [Theory]
    [InlineData("Other.OrchestratorAttribute")]
    [InlineData("Aix.Hosting.Orchestration.OrchestratorAttribute")]
    public void 无关程序集自定义同名特性_不解析它的方法依赖(string attributeName)
    {
        var entry = Sample("Game.Boot", ("Configure", "game", Shape.Valid));
        var other = Path.Combine(_dir.FullName, "Unrelated.dll");
        var builder = new PersistedAssemblyBuilder(new AssemblyName("Unrelated"), typeof(object).Assembly);
        var module = builder.DefineDynamicModule("Unrelated");
        var marker = module.DefineType(attributeName, TypeAttributes.Public, typeof(Attribute));
        marker.DefineDefaultConstructor(MethodAttributes.Public);
        var fake = marker.CreateType();
        var type = module.DefineType("Other.Boot", TypeAttributes.Public);
        var method = type.DefineMethod("Run", MethodAttributes.Public | MethodAttributes.Static, typeof(void), []);
        method.SetCustomAttribute(new CustomAttributeBuilder(fake.GetConstructor(Type.EmptyTypes)!, []));
        // 故意不提供 xunit.core。无关的方法特性不应阻断编排入口查找。
        method.SetCustomAttribute(new CustomAttributeBuilder(typeof(FactAttribute).GetConstructor(Type.EmptyTypes)!, []));
        method.GetILGenerator().Emit(OpCodes.Ret);
        type.CreateType();
        builder.Save(other);
        var assemblies = Assemblies.FromFiles([entry, other, typeof(OrchestratorAttribute).Assembly.Location]);
        using var inspector = assemblies.CreateTypeInspector();
        var expected = Path.GetFileNameWithoutExtension(entry);
        Assert.Equal(expected, FindOrchestrator(inspector, "game").AssemblyName);
        Assert.NotEmpty(inspector.Types);
        Assert.Equal(expected, FindOrchestrator(inspector, "game").AssemblyName);
    }

    [Fact]
    public void 编排入口同类的普通方法缺少特性依赖不影响查找()
    {
        var path = Path.Combine(_dir.FullName, "Mixed.dll");
        var builder = new PersistedAssemblyBuilder(new AssemblyName("Mixed"), typeof(object).Assembly);
        var type = builder.DefineDynamicModule("Mixed").DefineType("Game.Boot", TypeAttributes.Public);
        Define(type, "Start", "game", Shape.Valid);
        var other = type.DefineMethod("Other", MethodAttributes.Public | MethodAttributes.Static, typeof(void), []);
        other.SetCustomAttribute(new CustomAttributeBuilder(typeof(FactAttribute).GetConstructor(Type.EmptyTypes)!, []));
        other.GetILGenerator().Emit(OpCodes.Ret);
        type.CreateType();
        builder.Save(path);
        var assemblies = Assemblies.FromFiles([path, typeof(OrchestratorAttribute).Assembly.Location]);
        using var inspector = assemblies.CreateTypeInspector();
        var entry = FindOrchestrator(inspector, "game");
        Assert.Equal("Mixed", entry.AssemblyName);
        Assert.NotEmpty(inspector.Types);
        Assert.Equal(entry, FindOrchestrator(inspector, "game"));
    }

    [Fact]
    public void 无匹配时指出节点类型_不回退到其他入口或未标注方法()
    {
        var file = Sample("Game.Boot", ("Game", "game", Shape.Unmarked), ("Login", "login", Shape.Valid));
        var error = Assert.Throws<Exception>(() => Find("game", file));
        Assert.Equal("No orchestrator found for node type 'game'", error.Message);
    }

    [Fact]
    public void 其他节点的重复入口或错误签名不阻止当前节点启动()
    {
        var game = Sample("Game.Boot", ("Configure", "game", Shape.Valid));
        var other = Sample("Other.Boot", ("A", "login", Shape.Valid), ("B", "LOGIN", Shape.Valid),
            ("Battle", "battle", Shape.Instance));
        Assert.Equal(Path.GetFileNameWithoutExtension(game), Find("game", game, other).AssemblyName);
    }

    [Fact]
    public void 不同程序集声明同一节点类型时报出两个入口()
    {
        var first = Sample("First.Boot", ("Start", "game", Shape.Valid));
        var second = Sample("Second.Boot", ("Configure", "GAME", Shape.Valid));
        var error = Assert.Throws<Exception>(() => Find("game", first, second));
        Assert.Contains("Duplicate orchestrators", error.Message);
        Assert.Contains("First.Boot.Start", error.Message);
        Assert.Contains("Second.Boot.Configure", error.Message);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void 拒绝空节点类型(string nodeType)
    {
        var file = Sample("Game.Boot", ("Start", nodeType, Shape.Valid));
        var error = Assert.Throws<Exception>(() => Find("game", file));
        Assert.Contains("Empty orchestrator node type", error.Message);
        Assert.Contains("Game.Boot.Start", error.Message);
    }

    [Theory]
    [InlineData(Shape.Private)]
    [InlineData(Shape.Instance)]
    [InlineData(Shape.GenericMethod)]
    [InlineData(Shape.GenericClass)]
    [InlineData(Shape.NoArgs)]
    [InlineData(Shape.ExtraArg)]
    [InlineData(Shape.WrongType)]
    [InlineData(Shape.ByRef)]
    [InlineData(Shape.ReturnsValue)]
    [InlineData(Shape.AsyncVoid)]
    public void 拒绝无效编排方法并报告要求的签名(Shape shape)
    {
        var file = Sample("Game.Boot", ("Start", "game", shape));
        var error = Assert.Throws<Exception>(() => Find("game", file));
        Assert.Contains("Game.Boot.Start", error.Message);
        Assert.Contains("public static void method(Orchestration)", error.Message);
    }
}
