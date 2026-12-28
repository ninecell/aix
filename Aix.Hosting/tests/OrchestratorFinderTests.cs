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
public sealed class OrchestratorFinderTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-orchestrator-");

    public void Dispose() => _dir.Delete(true);

    public enum Shape { Valid, Unmarked, Private, Instance, GenericMethod, GenericClass, NoArgs, ExtraArg, WrongType, ByRef, ReturnsValue, AsyncVoid }

    // 生成一份包含多个编排方法的程序集，供元数据扫描和运行时装载使用。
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

    // 每次扫描释放后只保留程序集名和方法编号。
    private static (string AssemblyName, int MethodToken) Find(string nodeType, params string[] files)
    {
        using var types = TypeScanner.ScanFiles(files);
        return OrchestratorFinder.Find(types, files.ToHashSet(), nodeType);
    }

    [Fact]
    public void 同一类型可编排多种节点_忽略大小写_仅扫描元数据()
    {
        var file = Sample("Game.Boot", ("Start", "game", Shape.Valid), ("Login", "login", Shape.Valid));
        using var types = TypeScanner.ScanFiles([file, file]);
        var files = new HashSet<string> { file };
        var game = OrchestratorFinder.Find(types, files, "GAME");
        var login = OrchestratorFinder.Find(types, files, "Login");
        Assert.Equal(Path.GetFileNameWithoutExtension(file), game.AssemblyName);
        Assert.NotEqual(game.MethodToken, login.MethodToken);
        Assert.Equal(game, OrchestratorFinder.Find(types, files, "game"));
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == game.AssemblyName);
    }

    [Fact]
    public void 清单外的同类型入口不参与选择_删除文件后仍能从原集合定位方法()
    {
        var file = Sample("Game.Boot", ("Configure", "game", Shape.Valid));
        var other = Sample("Other.Boot", ("Other", "game", Shape.Valid));
        var hosting = typeof(OrchestratorAttribute).Assembly;
        var assemblies = Assemblies.FromFiles([file, other, hosting.Location]);
        File.Delete(file);
        File.Delete(other);
        using var types = assemblies.ScanTypes([file, other]);
        var first = OrchestratorFinder.Find(types, new HashSet<string> { file }, "game");
        var second = OrchestratorFinder.Find(types, new HashSet<string> { other }, "game");
        Assert.NotEqual(first.AssemblyName, second.AssemblyName);
        using var context = assemblies.CreateContext("test", first.AssemblyName, hosting);
        var assembly = context.Require(first.AssemblyName);
        var method = Assert.IsAssignableFrom<MethodInfo>(assembly.ManifestModule.ResolveMethod(first.MethodToken));
        Assert.Equal("Configure", method.Name);
        method.CreateDelegate<Action<Orchestration>>()(new Orchestration());
    }

    [Fact]
    public void 无匹配时指出节点类型_不回退到其他入口或未标注方法()
    {
        var file = Sample("Game.Boot", ("Game", "game", Shape.Unmarked), ("Login", "login", Shape.Valid));
        var error = Assert.Throws<Exception>(() => Find("game", file));
        Assert.Equal("No orchestrator found for node type 'game'", error.Message);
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
