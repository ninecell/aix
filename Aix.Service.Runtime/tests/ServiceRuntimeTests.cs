using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.Loader;
using Aix.Alc;
using Aix.Core;
using Xunit;

namespace Aix.Service.Runtime.Tests;

public sealed class ServiceRuntimeTests
{
    private sealed class Context : IServiceContext
    {
        public IServiceIdentity Identity { get; } = new ServiceIdentity("test.agent", "17");
        public IServiceReference Self => throw new NotSupportedException();
    }

    [Fact]
    public void 同一实例两代入口类型独立_注入同一上下文_失败候选退役()
    {
        var dir = Directory.CreateTempSubdirectory("service-runtime-");
        try
        {
            var name = $"Game{Guid.NewGuid():N}";
            var file = Path.Combine(dir.FullName, name + ".dll");
            var builder = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
            var type = builder.DefineDynamicModule(name).DefineType("Game.Agent", TypeAttributes.Public, typeof(Service));
            type.DefineDefaultConstructor(MethodAttributes.Public);
            var ctor = typeof(ServiceDescriptorAttribute).GetConstructor([typeof(string)])!;
            type.SetCustomAttribute(new CustomAttributeBuilder(ctor, ["test.agent"]));
            type.CreateType();
            builder.Save(file);
            var plan = AssemblyPlan.FromFiles([file], typeof(Service).Assembly, typeof(IService).Assembly);
            var descriptor = new ServiceDescriptor { Kind = "test.agent", AssemblyName = name, ClassName = "Game.Agent" };
            var definition = new ServiceDefinition(descriptor, plan);
            var context = new Context();
            using var old = ServiceRuntime.Create(definition, context, 17, 1);
            using var next = ServiceRuntime.Create(definition, context, 17, 2);
            Assert.NotSame(old.Service.GetType(), next.Service.GetType());
            Assert.Same(context, old.Service.Context);
            Assert.Same(context, next.Service.Context);
            Assert.True(AssemblyLoadContext.GetLoadContext(old.Service.GetType().Assembly)!.IsCollectible);
            Assert.Equal(2, ContextRegistry.GetInfo(next.ContextId)!.Generation);
            var invalid = new ServiceDefinition(descriptor with { ClassName = "Game.Absent" }, plan);
            Assert.Throws<TypeLoadException>(() => ServiceRuntime.Create(invalid, context, 17, 3));
            Assert.DoesNotContain(ContextRegistry.FindByAssembly(name), c => c.Generation == 3 && c.State == ContextState.Active);
            Assert.Equal(ContextState.Active, ContextRegistry.GetInfo(old.ContextId)!.State);
        }
        finally { dir.Delete(true); }
    }
}
