using System.Reflection;
using Aix.Core.Service;
using Xunit;

namespace Aix.Core.Tests.Service;

[Collection(ServicesCollection.Name)]
public sealed class RegistrationTests
{
    private const string SharedKind = "Tests.Registration.Shared";

    [Service(SharedKind, Amount = 0)] private sealed class First : ServiceBase;
    [Service(SharedKind, Amount = 0)] private sealed class Second : ServiceBase;
    [Service("Tests.Registration.Abstract")] private abstract class AbstractService : ServiceBase;
    [Service("Tests.Registration.NoCtor")] private sealed class NoCtor : ServiceBase
    {
        public NoCtor(int id) { }
    }

    [Fact]
    public void 同名不同类_两种泛型创建都拒绝_查询也不会返回别的服务()
    {
        Assert.False(Meta.Get<First>(out _));
        var first = Services.New<First>();
        Assert.True(Meta.Get<First>(out var registered));
        Assert.Equal(typeof(First), registered.Class);
        Assert.Equal(Identity.Of(1), first.Identity);

        var conflict = $"conflict service metadata found: kind:{SharedKind}, class:{typeof(Second)}, " +
                       $"kind:{SharedKind}, class:{typeof(First)}";
        Assert.Equal(conflict, Assert.Throws<Exception>(() => Services.New<Second>()).Message);
        var id = Identity.Of(500);
        Assert.Equal(conflict, Assert.Throws<Exception>(() => Services.New<Second>(id)).Message);
        Assert.False(Reference.Exists(SharedKind, id));
        Assert.False(Meta.Get<Second>(out var missing));
        Assert.Equal(default, missing);
        Assert.Throws<Exception>(() => Reference.Get<Second>(first.Identity));
        Assert.Same(first, Reference.Get<First>(first.Identity));
        Assert.Equal(Identity.Of(2), Services.New<First>().Identity);
    }

    [Fact]
    public void 无法实例化的服务_只读声明可以_自动登记失败后不留记录()
    {
        var abstractMeta = Meta.Resolve<AbstractService>();
        var noCtor = Meta.Resolve<NoCtor>();
        var e = Assert.Throws<Exception>(() => Services.New<AbstractService>());
        Assert.Equal($"service type is abstract: {typeof(AbstractService).FullName}", e.Message);
        e = Assert.Throws<Exception>(() => Services.New<NoCtor>(Identity.Of(7)));
        Assert.Equal($"service type has no public parameterless constructor: {typeof(NoCtor).FullName}", e.Message);
        Assert.False(Meta.Get(abstractMeta.Kind, out _));
        Assert.False(Meta.Get(noCtor.Kind, out _));
    }

    [Fact]
    public void 重复登记同类_保留并返回表里已有的声明()
    {
        var meta = Meta.Resolve<Existing>() with { Weight = 42 };
        Meta.Add(meta);
        Meta.Add(Meta.Resolve<Existing>());
        Assert.Equal(42, Meta.Resolve<Existing>(save: true).Weight);
        Assert.True(Meta.Get<Existing>(out var actual));
        Assert.Equal(42, actual.Weight);
    }

    [Service("Tests.Registration.Existing")] private sealed class Existing : ServiceBase;

    // 指定扫描的类型及顺序，避免把测试程序集里的其它非法声明也扫进来。
    private sealed class SampleAssembly(params Type[] types) : Assembly
    {
        public override Type[] GetTypes() => types;
    }

    [Fact]
    public void 扫描时同类可重复_不同类不能覆盖同一个kind()
    {
        var assembly = new SampleAssembly(typeof(First));
        var scanned = Services.Discover([assembly, assembly]);
        Assert.Equal(typeof(First), scanned[SharedKind].Class);
        var error = Assert.Throws<Exception>(() => Services.Discover([assembly, new SampleAssembly(typeof(Second))]));
        Assert.Equal($"conflict service metadata found: kind:{SharedKind}, class:{typeof(Second)}, " +
                     $"kind:{SharedKind}, class:{typeof(First)}", error.Message);
    }
}
