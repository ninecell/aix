using System.Reflection;
using System.Reflection.Emit;
using Aix.Core;
using Aix.Conf;
using Xunit;

namespace Aix.Service.Runtime.Tests;

// 验证扫描只返回通过校验的服务描述，启动服务系统时才发布传入的定义。
public sealed class ServiceRegistryTests : IDisposable
{
    // 存放本次测试动态生成的样例程序集。
    private readonly string _dir = Directory.CreateTempSubdirectory("aix-discovery-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    // 从指定程序集文件读取服务描述，返回前释放扫描上下文。
    private static IDictionary<string, ServiceDescriptor> Discover(string[] files)
    {
        var assemblies = Aix.Alc.Assemblies.FromFiles([.. files, typeof(Service).Assembly.Location,
            typeof(IService).Assembly.Location, typeof(Section).Assembly.Location, typeof(Config).Assembly.Location]);
        var names = files.Select(file => Assert.IsType<Aix.Alc.AssemblyImage>(assemblies.GetByFile(file)).Identity.Name);
        using var inspector = assemblies.CreateTypeInspector(names);
        inspector.Scan();
        return ServiceDiscovery.Discover(inspector);
    }

    // 生成只包含一个服务声明的程序集文件，不将样例加载到测试进程。
    // 说明：每个样例使用不同的程序集名和类名，方便区分名称冲突的来源。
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

    // 重复传入同一文件，并让它依赖含其他服务的程序集。通过结果数量、已加载程序集和文件独占访问检查扫描范围及资源释放。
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

    // 提供合法配置类型，使样例引用包含另一个服务的测试程序集。
    public sealed record Config : Section
    {
        public override string SectionName => "test";
    }

    // 用零实例数、依赖数组和超出 32 位整数范围的权重检验声明解析。
    [ServiceDescriptorAttribute("test.Local", Amount = 0, Depends = ["a", "b"], Weight = 5_000_000_000L,
        Conf = typeof(Config))]
    private sealed class Local : Service;

    // 用实际类型的解析结果作对照，尤其检查数组内容和大整数权重是否完整。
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

    // 两个程序集只有服务种类相同，错误应列出双方来源，原有登记项应保持不变。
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

    // 发布后修改原描述及依赖数组，再尝试重复启动，确认登记内容不再受外部修改影响。
    [Fact]
    public void 启动只发布传入的描述_重复启动不能覆盖名册()
    {
        var table = new Dictionary<string, ServiceDescriptor>
        {
            ["first"] = new() { Kind = "first", AssemblyName = "Sample", ClassName = "Sample.First", Amount = 1, Weight = 1 },
            ["test.Local"] = ServiceDescriptor.Resolve<Local>()
        };
        var plan = Aix.Alc.AssemblyPlan.FromFiles([], Aix.Alc.AssemblyExport.FromDefault(typeof(Local).Assembly));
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

    // 给不合格的类也加上服务声明，防止扫描时直接跳过并掩盖声明错误。
    [Fact]
    public void 非服务类型和抽象服务不能登记()
    {
        var ordinary = Sample("ordinary", typeof(object));
        var abstractType = Sample("abstract", attributes: TypeAttributes.Public | TypeAttributes.Abstract);
        Assert.Contains("derive", Assert.Throws<Exception>(() => Discover([ordinary])).Message);
        Assert.Contains("concrete", Assert.Throws<Exception>(() => Discover([abstractType])).Message);
    }

    // 分别使用不符合约定的配置类型和含空格的名称，检查诊断能否指向具体错误。
    [Fact]
    public void 拒绝非法配置类型和空白服务名()
    {
        var bad = Sample("bad", conf: typeof(string));
        var blank = Sample("invalid kind");
        Assert.Contains("config", Assert.Throws<Exception>(() => Discover([bad])).Message);
        Assert.Contains("kind", Assert.Throws<Exception>(() => Discover([blank])).Message);
    }
}
