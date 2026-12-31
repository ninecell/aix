using System.Reflection;
using System.Reflection.Emit;
using Aix.Alc;
using Aix.Core;
using Aix.Hosting.Reload;
using Aix.Service;
using Aix.Service.Messaging;
using Aix.Service.Runtime;
using Serve = Aix.Service.Service;
using Xunit;

namespace Aix.Hosting.Tests;

// 检查单例重载能否保留服务引用、拒绝过期请求，并在连续更新时沿用已生效的依赖。
[Collection(nameof(BootNode))]
public sealed class ReloaderTests(BootNode node) : IDisposable
{
    private const string Kind = "sample.Agent";
    private readonly DirectoryInfo _dir = Directory.CreateTempSubdirectory("aix-reload-");
    private string Entry => Path.Combine(_dir.FullName, "SampleBoot.dll");
    private string Prices => Path.Combine(_dir.FullName, "Prices.dll");
    private string Rates => Path.Combine(_dir.FullName, "Rates.dll");

    public void Dispose() => _dir.Delete(true);

    [Fact]
    public async Task 单例换代_失败保留旧代_连续更新只需提供改动的文件()
    {
        var id = new ServiceIdentity(Kind, "main");
        var original = Assert.IsAssignableFrom<IServiceReference>(Serve.GetReference(id));
        var before = Active(Kind);
        var counter = Active("sample.Counter");
        var startup = node.Assemblies.Get("SampleBoot");
        RejectInvalidCandidates();
        var (broken, _) = Prepare(fail: true);
        await Assert.ThrowsAsync<CallException>(broken.Apply);
        Assert.Equal(before.Id, Active(Kind).Id);
        Assert.Same(original, Serve.GetReference(id));

        // 两次准备都基于同一版本，先应用其中一个后，另一个就不应再覆盖已生效的版本。
        var (stale, _) = Prepare();
        var (candidate, expected) = Prepare();
        await candidate.Apply();
        var after = Active(Kind);
        Assert.NotEqual(before.Id, after.Id);
        var originalVersion = Assert.IsType<ServiceVersion>(ServiceRegistry.VersionOf(before));
        var currentVersion = Assert.IsType<ServiceVersion>(ServiceRegistry.VersionOf(after));
        Assert.Equal(originalVersion.InstanceId, currentVersion.InstanceId);
        Assert.Equal(before.Id, currentVersion.ReplacesId);
        Assert.Equal(expected, Assert.Single(after.Assemblies, a => a.Name == "SampleBoot").Mvid);
        var error = await Assert.ThrowsAsync<CallException>(stale.Apply);
        Assert.Contains("definition changed", error.Message);
        Assert.Equal(after.Id, Active(Kind).Id);

        await CheckUpdates(original);
        Assert.Equal(counter.Id, Active("sample.Counter").Id);
        Assert.Same(original, Serve.GetReference(id));
        Assert.Same(startup, node.Assemblies.Get("SampleBoot"));
    }

    // 查找指定示例单例当前使用的唯一活动加载上下文。
    private static ContextInfo Active(string kind) =>
        Assert.Single(BootNode.RunningSamples(), c => c.Name == $"{kind}:main");

    // 检查准备阶段能否拒绝不支持的服务、改动过的依赖关系和无关文件。
    private void RejectInvalidCandidates()
    {
        Assert.Throws<NotSupportedException>(() => Reloader.Prepare("sample.Cleanup", []));
        Assert.Throws<NotSupportedException>(() => Reloader.Prepare("Aix.AdminConsole", []));
        Assert.Throws<NotSupportedException>(() => Prepare(2));
        string[][] invalid = [[], ["sample.missing"], ["sample.Counter", "sample.missing"], ["sample.Counter", "sample.Counter"]];
        foreach (var depends in invalid)
            Assert.Throws<NotSupportedException>(() => Prepare(depends: depends));
        Assert.Throws<FileLoadException>(() => Reloader.Prepare(Kind, [typeof(Serve).Assembly.Location]));
        WriteLibrary(Prices, "unused");
        var unused = Assert.Throws<FileLoadException>(() => Reloader.Prepare(Kind, [Prices]));
        Assert.Contains("not used", unused.Message);
        File.Delete(Prices);
    }

    // 先更新价格库，再单独更新汇率库，检查第二次更新后价格是否仍为新版。
    // 说明：每次准备后立即删除文件，确保应用更新时不再依赖这些文件。
    private async Task CheckUpdates(IServiceReference agent)
    {
        async Task<string?> Read() => (await agent.Request(new AdminRequest(), TimeSpan.FromSeconds(5)))?.Output;
        Assert.Equal("P1/R1", await Read());
        WriteLibrary(Prices, "P2");
        var first = Reloader.Prepare(Kind, [Prices]);
        File.Delete(Prices);
        await first.Apply();
        Assert.Equal("P2/R1", await Read());
        WriteLibrary(Rates, "R2");
        var second = Reloader.Prepare(Kind, [Rates]);
        File.Delete(Rates);
        await second.Apply();
        Assert.Equal("P2/R2", await Read());
    }

    // 生成新版示例服务及两个私有依赖库，返回待应用的更新和新程序集的模块标识。
    // 说明：新旧程序集同名但服务类型不同。fail 为 true 时，新类型的静态构造函数会抛出异常。
    private (Reloader Reload, Guid Mvid) Prepare(int amount = 1, bool fail = false, string[]? depends = null)
    {
        var assembly = new PersistedAssemblyBuilder(new AssemblyName("SampleBoot"), typeof(object).Assembly);
        var type = assembly.DefineDynamicModule("SampleBoot").DefineType("SampleBoot.NewAgent", TypeAttributes.Public, typeof(Serve));
        type.DefineDefaultConstructor(MethodAttributes.Public);
        var attr = typeof(ServiceDescriptorAttribute);
        // 服务声明提供接收名称的构造函数，实例数和依赖列表都是可写属性。
        type.SetCustomAttribute(new CustomAttributeBuilder(attr.GetConstructor([typeof(string)])!, [Kind],
            [attr.GetProperty(nameof(ServiceDescriptorAttribute.Amount))!, attr.GetProperty(nameof(ServiceDescriptorAttribute.Depends))!],
            [amount, depends ?? new[] { "sample.Counter" }]));
        if (fail)
        {
            var il = type.DefineTypeInitializer().GetILGenerator();
            // InvalidOperationException 提供公共无参构造函数，用来模拟类型初始化失败。
            il.Emit(OpCodes.Newobj, typeof(InvalidOperationException).GetConstructor(Type.EmptyTypes)!);
            il.Emit(OpCodes.Throw);
        }
        WriteHandler(type, WriteLibrary(Prices, "P1"), WriteLibrary(Rates, "R1"));
        type.CreateType();
        assembly.Save(Entry);
        string[] files = [Entry, Prices, Rates];
        try
        {
            var mvid = AssemblyImage.Read(Entry).Mvid;
            // 原版本不包含价格库和汇率库，首次引入它们时不能只提供服务程序集。
            Assert.Throws<FileLoadException>(() => Reloader.Prepare(Kind, [Entry]));
            return (Reloader.Prepare(Kind, files), mvid);
        }
        finally { foreach (var file in files) File.Delete(file); }
    }

    // 生成一个返回固定版本标记的依赖库，并返回读取该标记的方法。
    private static MethodInfo WriteLibrary(string file, string value)
    {
        var name = Path.GetFileNameWithoutExtension(file);
        var assembly = new PersistedAssemblyBuilder(new AssemblyName(name), typeof(object).Assembly);
        var type = assembly.DefineDynamicModule(name).DefineType(name, TypeAttributes.Public);
        var method = type.DefineMethod("Read", MethodAttributes.Static | MethodAttributes.Public, typeof(string), Type.EmptyTypes);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldstr, value);
        il.Emit(OpCodes.Ret);
        type.CreateType();
        assembly.Save(file);
        return method;
    }

    // 生成管理请求处理方法，让测试能从响应中同时读出价格库和汇率库的版本。
    private static void WriteHandler(TypeBuilder type, MethodInfo prices, MethodInfo rates)
    {
        var method = type.DefineMethod("Read", MethodAttributes.Public, typeof(Task<AdminResponse>), [typeof(AdminRequest)]);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ldnull);
        // 下列反射调用使用已知的响应构造函数、可写的 Output 属性、字符串拼接和任务创建方法。
        il.Emit(OpCodes.Newobj, typeof(AdminResponse).GetConstructor([typeof(bool), typeof(string)])!);
        il.Emit(OpCodes.Dup);
        il.Emit(OpCodes.Call, prices);
        il.Emit(OpCodes.Ldstr, "/");
        il.Emit(OpCodes.Call, rates);
        il.Emit(OpCodes.Call, typeof(string).GetMethod(nameof(string.Concat), [typeof(string), typeof(string), typeof(string)])!);
        il.Emit(OpCodes.Callvirt, typeof(AdminResponse).GetProperty(nameof(AdminResponse.Output))!.SetMethod!);
        il.Emit(OpCodes.Call, typeof(Task).GetMethod(nameof(Task.FromResult))!.MakeGenericMethod(typeof(AdminResponse)));
        il.Emit(OpCodes.Ret);
    }
}
