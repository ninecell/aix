using System.Reflection;
using System.Reflection.Emit;
using Aix.Alc;
using Aix.Core;
using Aix.Hosting.Reload;
using Aix.Service;
using Aix.Service.Messaging;
using Serve = Aix.Service.Service;
using Xunit;

namespace Aix.Hosting.Tests;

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

        var (stale, _) = Prepare();
        var (candidate, expected) = Prepare();
        await candidate.Apply();
        var after = Active(Kind);
        Assert.NotEqual(before.Id, after.Id);
        Assert.Equal(before.InstanceId, after.InstanceId);
        Assert.Equal(expected, Assert.Single(after.Assemblies, a => a.Name == "SampleBoot").Mvid);
        var error = await Assert.ThrowsAsync<CallException>(stale.Apply);
        Assert.Contains("definition changed", error.Message);
        Assert.Equal(after.Id, Active(Kind).Id);

        await CheckUpdates(original);
        Assert.Equal(counter.Id, Active("sample.Counter").Id);
        Assert.Same(original, Serve.GetReference(id));
        Assert.Same(startup, node.Assemblies.Get("SampleBoot"));
    }

    private static ContextInfo Active(string kind) =>
        Assert.Single(BootNode.RunningSamples(), c => c.Owner == $"{kind}:main");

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

    // 每次准备完就删除文件。两次分别更新一个库，第二次必须继续使用第一次更新后的价格。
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

    // 构造与启动程序集同名、入口类名不同的新版服务，新增两个私有依赖。
    private (Reloader Reload, Guid Mvid) Prepare(int amount = 1, bool fail = false, string[]? depends = null)
    {
        var assembly = new PersistedAssemblyBuilder(new AssemblyName("SampleBoot"), typeof(object).Assembly);
        var type = assembly.DefineDynamicModule("SampleBoot").DefineType("SampleBoot.NewAgent", TypeAttributes.Public, typeof(Serve));
        type.DefineDefaultConstructor(MethodAttributes.Public);
        var attr = typeof(ServiceDescriptorAttribute);
        type.SetCustomAttribute(new CustomAttributeBuilder(attr.GetConstructor([typeof(string)])!, [Kind],
            [attr.GetProperty(nameof(ServiceDescriptorAttribute.Amount))!, attr.GetProperty(nameof(ServiceDescriptorAttribute.Depends))!],
            [amount, depends ?? new[] { "sample.Counter" }]));
        if (fail)
        {
            var il = type.DefineTypeInitializer().GetILGenerator();
            il.Emit(OpCodes.Newobj, typeof(InvalidOperationException).GetConstructor(Type.EmptyTypes)!);
            il.Emit(OpCodes.Throw);
        }
        WriteHandler(type, WriteLibrary(Prices, "P1"), WriteLibrary(Rates, "R1"));
        type.CreateType();
        assembly.Save(Entry);
        string[] files = [Entry, Prices, Rates];
        try
        {
            var id = Metadata.Read(Entry).Guid;
            Assert.Throws<FileLoadException>(() => Reloader.Prepare(Kind, [Entry]));
            return (Reloader.Prepare(Kind, files), id);
        }
        finally { foreach (var file in files) File.Delete(file); }
    }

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

    // 返回 new AdminResponse(true) { Output = Prices.Read() + "/" + Rates.Read() }。
    private static void WriteHandler(TypeBuilder type, MethodInfo prices, MethodInfo rates)
    {
        var method = type.DefineMethod("Read", MethodAttributes.Public, typeof(Task<AdminResponse>), [typeof(AdminRequest)]);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldc_I4_1);
        il.Emit(OpCodes.Ldnull);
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
