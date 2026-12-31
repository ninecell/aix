using System.Reflection;
using System.Reflection.Emit;
using Aix.Alc;
using Aix.Core;
using Aix.Hosting.Booting;
using Aix.Hosting.Orchestration;
using Aix.Service.Runtime;
using Xunit;

namespace Aix.Hosting.Tests;

// 用不同程序集中的服务验证节点编排、依赖补全和管理命令入口的范围。
public sealed class NodeServicesTests : IDisposable
{
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-node-services-");

    public void Dispose() => _dir.Delete(true);

    [Fact]
    public void 字符串编排跨程序集补齐依赖_同模块其他服务只登记_普通下行依赖不能作为入口()
    {
        var helper = Library();
        var first = Module("Player", [("player", ["mail"]), ("session", [])], helper);
        var mail = Module("Mail", [("mail", ["store"])]);
        var store = Module("Store", [("store", [])]);
        var other = Module("Login", [("login", [])]);
        var assemblies = Assemblies.Scan([AppContext.BaseDirectory, _dir.FullName]);
        using var inspector = assemblies.CreateTypeInspector();
        var services = new ServiceDiscovery(inspector);
        var list = new ServiceList();
        list.Add("player");
        var order = StartupOrder.Expand(list.Entries, services.Resolve);
        Assert.Equal(["store", "mail", "player"], order.Select(s => s.Kind));
        Assert.Equal(["mail", "player", "session", "store"], services.Selected.Keys.Order());
        var node = new NodeAssemblies(assemblies, services.Selected.Values.Select(s => s.AssemblyName));
        Assert.True(node.Get(first).IsPrivate("Helpers"));
        Assert.True(node.Get(mail).IsPrivate(mail));
        Assert.True(node.Get(store).IsPrivate(store));
        Assert.Throws<FileLoadException>(() => node.Get("Helpers"));
        Assert.Throws<FileLoadException>(() => node.Get(other));
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name == first);
    }

    [Fact]
    public void 编排显式替换依赖后不再发现被移除的服务_其他模块的错误不影响本节点()
    {
        var first = Module("Player", [("player", ["missing"])]);
        var other = Module("Other", [("other", [])]);
        var assemblies = Assemblies.Scan([AppContext.BaseDirectory, _dir.FullName]);
        using var inspector = assemblies.CreateTypeInspector();
        var services = new ServiceDiscovery(inspector);
        var order = StartupOrder.Expand([new ServiceEntry("player") { Depends = [] }], services.Resolve);
        // 展开后的 Depends 一定有值，空数组表示没有依赖。
        Assert.Empty(Assert.Single(order).Depends!);
        Assert.Equal(first, Assert.Single(services.Selected).Value.AssemblyName);
        Assert.DoesNotContain(services.Selected.Values, s => s.AssemblyName == other);
        // 测试工程中有故意未继承 Service 的声明。选中该工程才应校验它。
        Assert.Contains("must derive", Assert.Throws<Exception>(() => services.Resolve("test.Alpha")).Message);
    }

    [Fact]
    public void 需要的服务有多个实现时报告冲突_未选中的重名服务不影响编排()
    {
        var left = Module("Left", [("duplicate", [])]);
        var right = Module("Right", [("duplicate", [])]);
        Module("Game", [("game", [])]);
        var assemblies = Assemblies.Scan([AppContext.BaseDirectory, _dir.FullName]);
        using var inspector = assemblies.CreateTypeInspector();
        var services = new ServiceDiscovery(inspector);
        Assert.NotNull(services.Resolve("game"));
        var error = Assert.Throws<Exception>(() => services.Resolve("duplicate"));
        Assert.Contains(left, error.Message);
        Assert.Contains(right, error.Message);
        Assert.Single(services.Selected);
    }

    [Fact]
    public void 同一程序集内的服务校验失败不留下部分登记_重试仍报告相同错误()
    {
        // 第二个声明的依赖名无效。校验失败时，第一个服务也不能进入已选清单。
        var name = Module("Broken", [("one", []), ("two", ["bad dependency"])]);
        var assemblies = Assemblies.Scan([AppContext.BaseDirectory, _dir.FullName]);
        using var inspector = assemblies.CreateTypeInspector();
        var services = new ServiceDiscovery(inspector);
        var first = Assert.Throws<Exception>(() => services.Include(name));
        Assert.Contains("Invalid service dependency", first.Message);
        Assert.Empty(services.Selected);
        Assert.Equal(first.Message, Assert.Throws<Exception>(() => services.Include(name)).Message);
    }

    // 生成不含服务和编排方法的依赖库，返回供服务字段引用的类型。
    private Type Library()
    {
        var assembly = new PersistedAssemblyBuilder(new AssemblyName("Helpers"), typeof(object).Assembly);
        var type = assembly.DefineDynamicModule("Helpers").DefineType("Helper", TypeAttributes.Public).CreateType();
        assembly.Save(Path.Combine(_dir.FullName, "Helpers.dll"));
        return type;
    }

    // 将一组服务写入同一程序集，返回程序集简单名。
    // 说明：服务之间只按名称声明依赖，不添加程序集引用，以验证编排能否按名称找到依赖。
    private string Module(string prefix, (string Kind, string[] Depends)[] services, Type? helper = null)
    {
        var name = $"{prefix}{Guid.NewGuid():N}";
        var assembly = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
        var module = assembly.DefineDynamicModule(name);
        var attr = typeof(ServiceDescriptorAttribute);
        foreach (var (kind, depends) in services)
        {
            var type = module.DefineType(name + "." + kind, TypeAttributes.Public, typeof(Service.Service));
            type.DefineDefaultConstructor(MethodAttributes.Public);
            if (helper is not null) type.DefineField("Helper", helper, FieldAttributes.Public);
            // ServiceDescriptorAttribute 提供接收 Kind 的构造函数及可写的 Depends 属性。
            type.SetCustomAttribute(new CustomAttributeBuilder(attr.GetConstructor([typeof(string)])!, [kind],
                [attr.GetProperty(nameof(ServiceDescriptorAttribute.Depends))!], [depends]));
            type.CreateType();
        }
        assembly.Save(Path.Combine(_dir.FullName, name + ".dll"));
        return name;
    }
}
