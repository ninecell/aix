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
        using var types = assemblies.ScanTypes();
        var services = new ServiceDiscovery(types);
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
        using var types = assemblies.ScanTypes();
        var services = new ServiceDiscovery(types);
        var order = StartupOrder.Expand([new ServiceEntry("player") { Depends = [] }], services.Resolve);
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
        using var types = assemblies.ScanTypes();
        var services = new ServiceDiscovery(types);
        Assert.NotNull(services.Resolve("game"));
        var error = Assert.Throws<Exception>(() => services.Resolve("duplicate"));
        Assert.Contains(left, error.Message);
        Assert.Contains(right, error.Message);
        Assert.Single(services.Selected);
    }

    // 创建一个只有普通类型的库，作为服务的下行依赖，不包含编排入口或服务。
    private Type Library()
    {
        var assembly = new PersistedAssemblyBuilder(new AssemblyName("Helpers"), typeof(object).Assembly);
        var type = assembly.DefineDynamicModule("Helpers").DefineType("Helper", TypeAttributes.Public).CreateType();
        assembly.Save(Path.Combine(_dir.FullName, "Helpers.dll"));
        return type;
    }

    // 将一组服务写入同一程序集，依赖只按服务名称声明，不添加相应的项目引用。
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
