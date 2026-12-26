using System.Reflection;
using System.Reflection.Emit;
using Aix.Alc;
using Aix.Core;
using Aix.Hosting.Booting;
using Aix.Hosting.Orchestration;
using Xunit;

namespace Aix.Hosting.Tests;

using Orchestration = Aix.Hosting.Orchestration.Orchestration;

// 检查节点能否在指定的程序集范围内找出唯一可实例化的编排器。
public sealed class OrchestratorFinderTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-orchestrator-");

    public void Dispose() => _dir.Delete(true);

    // 用于区分可正常实例化的编排器和各类无效声明。
    private enum Shape { Normal, Abstract, Generic, PrivateConstructor, Interface }

    // 生成一个包含服务和指定编排器声明的示例程序集，返回文件路径。
    // 说明：每个样例单独写入文件，方便验证扫描类型时无需加载程序集执行代码。
    private string Sample(string kind, Shape shape = Shape.Normal)
    {
        var name = $"Sample{Guid.NewGuid():N}";
        var assembly = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
        var module = assembly.DefineDynamicModule(name);
        DefineOrchestrator(module, kind + ".Boot", shape);

        var service = module.DefineType("Sample.Agent", TypeAttributes.Public, typeof(Aix.Service.Service));
        service.DefineDefaultConstructor(MethodAttributes.Public);
        // 服务声明特性提供只接收服务名称的公共构造函数。
        var ctor = typeof(ServiceDescriptorAttribute).GetConstructor([typeof(string)])!;
        service.SetCustomAttribute(new CustomAttributeBuilder(ctor, [kind]));
        service.CreateType();
        var file = Path.Combine(_dir.FullName, name + ".dll");
        assembly.Save(file);
        return file;
    }

    // 根据测试场景生成正常实现、接口或不满足实例化条件的编排器类型。
    private static void DefineOrchestrator(ModuleBuilder module, string name, Shape shape)
    {
        if (shape == Shape.Interface)
        {
            module.DefineType(name, TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract,
                null, [typeof(IOrchestrator)]).CreateType();
            return;
        }

        var flags = TypeAttributes.Public;
        if (shape == Shape.Abstract) flags |= TypeAttributes.Abstract;
        var type = module.DefineType(name, flags, typeof(object), [typeof(IOrchestrator)]);
        if (shape == Shape.Generic) type.DefineGenericParameters("T");
        type.DefineDefaultConstructor(shape == Shape.PrivateConstructor ? MethodAttributes.Private : MethodAttributes.Public);
        var method = type.DefineMethod(nameof(IOrchestrator.Orchestrate),
            MethodAttributes.Public | MethodAttributes.Virtual, typeof(Orchestration), Type.EmptyTypes);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldnull);
        il.Emit(OpCodes.Ret);
        type.CreateType();
    }

    // 在指定文件中查找唯一的编排器，返回其完整类型名。
    // 说明：测试生成的具体编排器都带有完整类型名。
    private static string Find(params string[] files)
    {
        using var types = TypeScanner.ScanFiles(files);
        return OrchestratorFinder.Find(types, files.ToHashSet()).FullName!;
    }

    [Fact]
    public void 编排器必须来自候选文件_不执行样例程序集()
    {
        var file = Sample("test.App");
        var builtin = Sample("test.Builtin");
        using var types = TypeScanner.ScanFiles([builtin, file, file]);
        var entry = OrchestratorFinder.Find(types, new HashSet<string> { file });
        Assert.Equal(file, entry.Assembly.Location);
        Assert.Equal(file, types.SourceFile(entry));
        Assert.Equal("test.App.Boot", entry.FullName);
        foreach (var path in new[] { file, builtin })
            Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(),
                a => a.GetName().Name == Path.GetFileNameWithoutExtension(path));
    }

    [Fact]
    public void 登记文件删除后_清单外程序集里的编排器不能入选()
    {
        var file = Sample("test.App", Shape.Abstract);
        var other = Sample("test.Other");
        var assemblies = Assemblies.FromFiles([file, other, typeof(IOrchestrator).Assembly.Location,
            typeof(Aix.Service.Service).Assembly.Location, typeof(IService).Assembly.Location]);
        File.Delete(file);
        File.Delete(other);
        using var types = assemblies.ScanTypes([file, other]);
        var e = Assert.Throws<Exception>(() => OrchestratorFinder.Find(types, new HashSet<string> { file }));
        Assert.Contains("no IOrchestrator", e.Message);

        var entry = OrchestratorFinder.Find(types, new HashSet<string> { other });
        Assert.Equal("test.Other.Boot", entry.FullName);
        Assert.Equal(other, types.SourceFile(entry));
    }

    [Fact]
    public void 同一份类型快照可以按不同候选范围独立查找编排器()
    {
        var file = Sample("test.App");
        var other = Sample("test.Other");
        using var types = TypeScanner.ScanFiles([file, other]);
        var candidates = new HashSet<string> { file };
        var entry = OrchestratorFinder.Find(types, candidates);
        Assert.Equal("test.App.Boot", entry.FullName);
        var second = OrchestratorFinder.Find(types, new HashSet<string> { other });
        Assert.Equal("test.Other.Boot", second.FullName);
        Assert.Same(entry, OrchestratorFinder.Find(types, candidates));
    }

    [Fact]
    public void 一个都没有_报错()
    {
        var e = Assert.Throws<Exception>(() => Find());
        Assert.Contains("no IOrchestrator", e.Message);
    }

    [Fact]
    public void 两个_报错点名两边()
    {
        var e = Assert.Throws<Exception>(() => Find(Sample("First"), Sample("Second")));
        Assert.Contains("First.Boot", e.Message);
        Assert.Contains("Second.Boot", e.Message);
    }

    [Fact]
    public void 没有public无参构造_报错()
    {
        var file = Sample("test.App", Shape.PrivateConstructor);
        var e = Assert.Throws<Exception>(() => Find(file));
        Assert.Contains("no public parameterless constructor", e.Message);
    }

    [Fact]
    public void 抽象类和接口不算数()
    {
        var files = new[] { Sample("abstract", Shape.Abstract), Sample("interface", Shape.Interface) };
        var e = Assert.Throws<Exception>(() => Find(files));
        Assert.Contains("no IOrchestrator", e.Message);
    }

    [Fact]
    public void 开放泛型_报错()
    {
        var file = Sample("test.App", Shape.Generic);
        var e = Assert.Throws<Exception>(() => Find(file));
        Assert.Contains("closed type", e.Message);
    }
}
