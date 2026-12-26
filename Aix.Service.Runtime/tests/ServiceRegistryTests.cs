using System.Reflection;
using System.Reflection.Emit;
using Aix.Core;
using Aix.Conf;
using Xunit;

namespace Aix.Service.Runtime.Tests;

public sealed class ServiceRegistryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("aix-discovery-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private static IDictionary<string, ServiceDescriptor> Discover(string[] files)
    {
        using var types = Aix.Alc.TypeScanner.ScanFiles(files);
        return ServiceDiscovery.Discover(types);
    }

    // 只写文件，不把样例装进测试进程。每份样例的程序集名和服务类名相互独立。
    private string Sample(string kind, Type? parent = null, Type? conf = null,
        TypeAttributes attributes = TypeAttributes.Public)
    {
        var name = $"Sample{Guid.NewGuid():N}";
        var assembly = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
        var module = assembly.DefineDynamicModule(name);
        var type = module.DefineType($"{name}.Agent", attributes, parent ?? typeof(Service));
        type.DefineDefaultConstructor(MethodAttributes.Public);
        var attr = typeof(ServiceDescriptorAttribute);
        var ctor = attr.GetConstructor([typeof(string)])!;
        type.SetCustomAttribute(conf is null
            ? new CustomAttributeBuilder(ctor, [kind])
            : new CustomAttributeBuilder(ctor, [kind],
                [attr.GetProperty(nameof(ServiceDescriptorAttribute.Conf))!], [conf]));
        type.CreateType();
        var file = Path.Combine(_dir, name + ".dll");
        assembly.Save(file);
        return file;
    }

    [Fact]
    public void 只读元数据_不装载业务程序集_不登记依赖中的其他服务()
    {
        var file = Sample("sample.Agent", conf: typeof(Config));
        var name = Path.GetFileNameWithoutExtension(file);
        var table = Discover([file, file]);
        var descriptor = Assert.Single(table).Value;
        Assert.Null(ServiceRegistry.GetDescriptor("sample.Agent"));
        Assert.Equal(name, descriptor.AssemblyName);
        Assert.Equal(name + ".Agent", descriptor.ClassName);
        Assert.Equal(1, descriptor.Amount);
        Assert.Equal(1L, descriptor.Weight);
        Assert.Empty(descriptor.Depends);
        Assert.DoesNotContain("test.Local", table.Keys);
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == name);
        using var exclusive = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    public sealed record Config : Section
    {
        public override string SectionName => "test";
    }

    [ServiceDescriptorAttribute("test.Local", Amount = 0, Depends = ["a", "b"], Weight = 5_000_000_000L,
        Conf = typeof(Config))]
    private sealed class Local : Service;

    [Fact]
    public void 显式参数在元数据与运行时解析结果一致()
    {
        var expected = ServiceDescriptor.Resolve<Local>();
        var table = Discover([typeof(Local).Assembly.Location]);
        var actual = table[expected.Kind];
        Assert.Equal(typeof(Local).FullName, actual.ClassName);
        Assert.Equal(0, actual.Amount);
        Assert.Equal(5_000_000_000L, actual.Weight);
        Assert.Equal(["a", "b"], actual.Depends);
        Assert.Equal(expected.Depends, actual.Depends);
        Assert.Equal(expected.Amount, actual.Amount);
        Assert.Equal(expected.Weight, actual.Weight);
    }

    [Fact]
    public void 重名失败_不发布半张表()
    {
        var old = ServiceRegistry.GetDescriptor("first");
        var first = Sample("duplicate");
        var second = Sample("duplicate");
        var error = Assert.Throws<Exception>(() => Discover([first, second]));
        Assert.Contains("duplicate", error.Message);
        Assert.Contains(Path.GetFileNameWithoutExtension(first), error.Message);
        Assert.Contains(Path.GetFileNameWithoutExtension(second), error.Message);
        Assert.Same(old, ServiceRegistry.GetDescriptor("first"));
        Assert.Null(ServiceRegistry.GetDescriptor("duplicate"));
    }

    [Fact]
    public void 启动只发布传入的描述_重复启动不能覆盖名册()
    {
        var table = new Dictionary<string, ServiceDescriptor>
        {
            ["first"] = new() { Kind = "first", AssemblyName = "Sample", ClassName = "Sample.First", Amount = 1, Weight = 1 },
            ["test.Local"] = ServiceDescriptor.Resolve<Local>()
        };
        var plan = Aix.Alc.AssemblyPlan.FromFiles([], typeof(Local).Assembly);
        ServiceSystem.Start(table, _ => plan);
        table["first"].Amount = 42;
        table["test.Local"].Depends[0] = "changed";
        var second = table["first"] with { Kind = "second" };
        Assert.Throws<InvalidOperationException>(() =>
            ServiceSystem.Start(new Dictionary<string, ServiceDescriptor> { [second.Kind] = second }, _ => plan));
        Assert.Equal(1, ServiceRegistry.GetDescriptor("first")!.Amount);
        Assert.Equal("a", ServiceRegistry.GetDescriptor("test.Local")!.Depends[0]);
        Assert.Null(ServiceRegistry.GetDescriptor("second"));
    }

    [Fact]
    public void 非服务类型和抽象服务不能登记()
    {
        var ordinary = Sample("ordinary", typeof(object));
        var abstractType = Sample("abstract", attributes: TypeAttributes.Public | TypeAttributes.Abstract);
        Assert.Contains("derive", Assert.Throws<Exception>(() => Discover([ordinary])).Message);
        Assert.Contains("concrete", Assert.Throws<Exception>(() => Discover([abstractType])).Message);
    }

    [Fact]
    public void 拒绝非法配置类型和空白服务名()
    {
        var bad = Sample("bad", conf: typeof(string));
        var blank = Sample("invalid kind");
        Assert.Contains("config", Assert.Throws<Exception>(() => Discover([bad])).Message);
        Assert.Contains("kind", Assert.Throws<Exception>(() => Discover([blank])).Message);
    }
}
