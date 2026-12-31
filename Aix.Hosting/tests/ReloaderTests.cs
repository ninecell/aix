using System.Reflection;
using System.Reflection.Emit;
using Aix.Alc;
using Aix.Core;
using Aix.Hosting.Booting;
using Aix.Hosting.Reload;
using Aix.Service;
using Aix.Service.Messaging;
using Aix.Service.Runtime;
using Serve = Aix.Service.Service;
using Xunit;

namespace Aix.Hosting.Tests;

// 检查单例重载能否保留服务引用、拒绝过期请求，并在连续更新时沿用已生效的依赖。
public sealed class ReloaderTests
{
    private const string Kind = "sample.Agent";
    private readonly Lazy<DirectoryInfo> _directory = new(() => Directory.CreateTempSubdirectory("aix-reload-"));
    private string Entry => Path.Combine(_directory.Value.FullName, "SampleBoot.dll");
    private string Prices => Path.Combine(_directory.Value.FullName, "Prices.dll");
    private string Rates => Path.Combine(_directory.Value.FullName, "Rates.dll");

    [Fact]
    public async Task 单例换代_失败保留旧代_连续更新只需提供改动的文件()
    {
        // 本用例实际发布新集合，不能替换其他测试共用的节点计划。
        if (await TestProcess.Fork(this)) return;
        var node = new BootNode();
        await node.InitializeAsync();
        try { await CheckReload(node); }
        finally
        {
            if (_directory.IsValueCreated) _directory.Value.Delete(true);
            await node.DisposeAsync();
        }
    }

    private async Task CheckReload(BootNode node)
    {
        var id = new ServiceIdentity(Kind, "main");
        var original = Assert.IsAssignableFrom<IServiceReference>(Serve.GetReference(id));
        var before = Active(Kind);
        var counter = Active("sample.Counter");
        var startup = node.Assemblies.Get("SampleBoot");
        RejectInvalidCandidates();
        await RejectSupersededPlan(before.Id);
        var (failure, broken, _) = Prepare(fail: true);
        Assert.True(failure.TryPublish());
        await Assert.ThrowsAsync<CallException>(broken.Apply);
        Assert.Equal(before.Id, Active(Kind).Id);
        Assert.Same(original, Serve.GetReference(id));

        // 两次准备都基于同一版本，先应用其中一个后，另一个就不应再覆盖已生效的版本。
        var (staleUpdate, stale, _) = Prepare();
        var (update, candidate, expected) = Prepare();
        Assert.True(update.TryPublish());
        Assert.False(staleUpdate.TryPublish());
        await candidate.Apply();
        var after = Active(Kind);
        Assert.NotEqual(before.Id, after.Id);
        var originalVersion = Assert.IsType<ServiceVersion>(ServiceRegistry.VersionOf(before));
        var currentVersion = Assert.IsType<ServiceVersion>(ServiceRegistry.VersionOf(after));
        Assert.Equal(originalVersion.InstanceId, currentVersion.InstanceId);
        Assert.Equal(before.Id, currentVersion.ReplacesId);
        Assert.Equal(expected, Assert.Single(after.Assemblies, a => a.Name == "SampleBoot").Mvid);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(stale.Apply);
        Assert.Contains("plan is not current", error.Message);
        var duplicate = await Assert.ThrowsAsync<CallException>(candidate.Apply);
        Assert.Contains("definition changed", duplicate.Message);
        Assert.Equal(after.Id, Active(Kind).Id);

        var committed = Assert.IsType<ServiceDefinition>(ServiceRegistry.GetDefinition(Kind));
        Assert.Equal(1, committed.Descriptor.Amount);
        Assert.Equal(["sample.Counter"], committed.Descriptor.Depends);
        await CheckUpdates(original);
        Assert.Equal(counter.Id, Active("sample.Counter").Id);
        Assert.Same(original, Serve.GetReference(id));
        Assert.Same(startup, node.Assemblies.Get("SampleBoot"));
        Assert.Equal(expected, Assemblies.Current.Find("SampleBoot").Mvid);
    }

    // 候选构造期间发布另一份计划，旧请求即使准备成功也必须取消。
    private async Task RejectSupersededPlan(long before)
    {
        var (pending, reload, _) = Prepare();
        Assert.True(pending.TryPublish());
        var newer = PrepareNode([]);
        AppContext.SetData("SampleBoot.Publish", (Action)(() => Assert.True(newer.TryPublish())));
        try
        {
            var error = await Assert.ThrowsAsync<InvalidOperationException>(reload.Apply);
            Assert.Contains("plan is not current", error.Message);
            Assert.Same(newer.Next, NodeAssemblies.Current);
            Assert.Equal(before, Active(Kind).Id);
        }
        finally { AppContext.SetData("SampleBoot.Publish", null); }
    }

    // 查找指定示例单例当前使用的唯一活动加载上下文。
    private static ContextInfo Active(string kind) =>
        Assert.Single(BootNode.RunningSamples(), c => c.Name == $"{kind}:main");

    // 检查单例限制、依赖关系和无关文件的可见范围。
    private void RejectInvalidCandidates()
    {
        Assert.Throws<NotSupportedException>(() => Reload("sample.Cleanup", []));
        Assert.Throws<NotSupportedException>(() => Reload("Aix.AdminConsole", []));
        Assert.Throws<NotSupportedException>(() => Prepare(2));
        string[][] invalid = [[], ["sample.missing"], ["sample.Counter", "sample.missing"], ["sample.Counter", "sample.Counter"]];
        foreach (var depends in invalid)
            Assert.Throws<NotSupportedException>(() => Prepare(depends: depends));
        Assert.Throws<FileLoadException>(() => ProcessAssemblies.Active.Prepare([], ["Aix.Service"]).TryValidate());
        WriteLibrary(Prices, "unused");
        // 进程可同时更新多个入口，无关文件应留在集合中而非混入单个服务的私有计划。
        var pending = PrepareNode([Prices]);
        Assert.NotNull(pending.Assemblies.Get("Prices"));
        Assert.False(pending.Next.Get("SampleBoot").IsPrivate("Prices"));
        File.Delete(Prices);
    }

    private static NodeAssemblies.Pending PrepareNode(string[] files)
    {
        var node = NodeAssemblies.Current;
        var update = ProcessAssemblies.Active.Prepare(files);
        return Assert.IsType<NodeAssemblies.Pending>(node.Prepare(update, ["SampleBoot"]));
    }

    private static (NodeAssemblies.Pending Update, Reloader Reload) Reload(string kind, string[] files)
    {
        var baseline = Assert.IsType<ServiceDefinition>(ServiceRegistry.GetDefinition(kind));
        var update = PrepareNode(files);
        var definition = update.Definition(baseline.Descriptor);
        var reload = Reloader.Prepare(baseline, definition);
        definition.Descriptor.Amount = 2;
        Array.Fill(definition.Descriptor.Depends, "changed-after-validation");
        return (update, reload);
    }

    // 先更新价格库，再单独更新汇率库，检查第二次更新后价格是否仍为新版。
    // 说明：每次准备后立即删除文件，确保应用更新时不再依赖这些文件。
    private async Task CheckUpdates(IServiceReference agent)
    {
        async Task<string?> Read() => (await agent.Request(new AdminRequest(), TimeSpan.FromSeconds(5)))?.Output;
        Assert.Equal("P1/R1", await Read());
        WriteLibrary(Prices, "P2");
        var (prices, first) = Reload(Kind, [Prices]);
        File.Delete(Prices);
        Assert.Equal("SampleBoot", Assert.Single(prices.ChangedEntries));
        Assert.True(prices.TryPublish());
        await first.Apply();
        Assert.Equal("P2/R1", await Read());
        WriteLibrary(Rates, "R2");
        var (rates, second) = Reload(Kind, [Rates]);
        File.Delete(Rates);
        Assert.Equal("SampleBoot", Assert.Single(rates.ChangedEntries));
        Assert.True(rates.TryPublish());
        await second.Apply();
        Assert.Equal("P2/R2", await Read());
    }

    // 生成新版示例服务及两个私有依赖库，返回待应用的更新和新程序集的模块标识。
    // 说明：新旧程序集同名但服务类型不同。fail 为 true 时，新类型的静态构造函数会抛出异常。
    private (NodeAssemblies.Pending Update, Reloader Reload, Guid Mvid) Prepare(int amount = 1, bool fail = false, string[]? depends = null)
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
        else
        {
            var il = type.DefineTypeInitializer().GetILGenerator();
            var done = il.DefineLabel();
            il.Emit(OpCodes.Ldstr, "SampleBoot.Publish");
            il.Emit(OpCodes.Call, typeof(AppContext).GetMethod(nameof(AppContext.GetData))!);
            il.Emit(OpCodes.Isinst, typeof(Action));
            var callback = il.DeclareLocal(typeof(Action));
            il.Emit(OpCodes.Stloc, callback);
            il.Emit(OpCodes.Ldloc, callback);
            il.Emit(OpCodes.Brfalse, done);
            il.Emit(OpCodes.Ldloc, callback);
            il.Emit(OpCodes.Callvirt, typeof(Action).GetMethod(nameof(Action.Invoke))!);
            il.MarkLabel(done);
            il.Emit(OpCodes.Ret);
        }
        WriteHandler(type, WriteLibrary(Prices, "P1"), WriteLibrary(Rates, "R1"));
        type.CreateType();
        assembly.Save(Entry);
        string[] files = [Entry, Prices, Rates];
        try
        {
            if (Assemblies.Current.Get("Prices") is null)
                Assert.Throws<FileLoadException>(() => PrepareNode([Entry]));
            var (update, reload) = Reload(Kind, files);
            return (update, reload, update.Assemblies.Find("SampleBoot").Mvid);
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
