using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Xunit;

namespace Aix.Alc.Tests;

// 验证更新时从完整集合扫描类型，按入口计划装载实际依赖。
public sealed class AssemblyUpdateTests
{
    [Fact]
    public async Task 更新入口后仍能扫描间接接口_运行时由共享来源加载接口()
    {
        if (await TestProcess.Fork(this)) return;
        var dir = Directory.CreateTempSubdirectory("aix-agent-");
        try
        {
            var baseFile = Path.Combine(dir.FullName, "BaseApi.dll");
            var serverFile = Path.Combine(dir.FullName, "ServerApi.dll");
            var agentFile = Path.Combine(dir.FullName, "Agent.dll");
            var server = WriteInterface(serverFile, "IServer", WriteInterface(baseFile, "IBase"));
            WriteAgent(agentFile, server, "old");
            var initial = Assemblies.FromFiles([baseFile, serverFile, agentFile]);
            ProcessAssemblies.Register(initial);
            using var owner = initial.CreateContext("server", "ServerApi");
            WriteAgent(agentFile, server, "new");
            var pending = ProcessAssemblies.Active.Prepare([agentFile]);
            foreach (var file in initial) File.Delete(file.Dll);

            Assert.True(pending.TryValidate());
            var next = pending.Assemblies;
            Assert.Same(initial.Find("BaseApi"), next.Find("BaseApi"));
            Assert.Contains(next.Find("Agent"), next.Dependents(["BaseApi"], true));
            Assert.Contains(next.Find("BaseApi"), next.Dependencies(["Agent"], true));
            Assert.Same(initial.Find("ServerApi"), Assert.Single(next.Dependencies("Agent")));
            using var inspector = next.CreateTypeInspector(["Agent"]);
            var derived = Assert.Single(Assert.Single(inspector.Types).GetInterfaces(), t => t.Name == "IServer");
            var contract = Assert.Single(derived.GetInterfaces(), t => t.Name == "IBase");
            Assert.Equal(baseFile, inspector.SourceFile(contract));

            var plan = next.Plan("Agent", owner.Export("ServerApi"));
            Assert.False(plan.IsPrivate("BaseApi"));
            Assert.True(pending.TryPublish());
            Assert.Same(next, Assemblies.Current);
            using var context = plan.CreateContext("agent");
            var agent = context.Require("Agent").CreateInstance("Agent");
            // 用提供方的接口调用新版实现，同时验证接口类型一致。
            var api = owner.Require("BaseApi").GetType("IBase", true)!;
            Assert.True(api.IsInstanceOfType(agent));
            Assert.Equal("new", api.GetMethod("Run")!.Invoke(agent, null));
            Assert.Null(context.Get("BaseApi"));
        }
        finally { dir.Delete(true); }
    }

    // 只有根接口声明方法，派生接口通过继承获得该方法。
    private static Type WriteInterface(string file, string name, Type? parent = null)
    {
        var library = Path.GetFileNameWithoutExtension(file);
        var assembly = new PersistedAssemblyBuilder(new AssemblyName(library), typeof(object).Assembly);
        var type = assembly.DefineDynamicModule(library).DefineType(name,
            TypeAttributes.Public | TypeAttributes.Interface | TypeAttributes.Abstract);
        if (parent is null)
            type.DefineMethod("Run", MethodAttributes.Public | MethodAttributes.Abstract | MethodAttributes.Virtual |
                MethodAttributes.NewSlot, typeof(string), Type.EmptyTypes);
        else type.AddInterfaceImplementation(parent);
        var result = type.CreateType();
        assembly.Save(file);
        return result;
    }

    // 只声明对派生接口的实现，避免生成对 BaseApi 的直接引用。
    private static void WriteAgent(string file, Type server, string version)
    {
        var assembly = new PersistedAssemblyBuilder(new AssemblyName("Agent"), typeof(object).Assembly);
        var type = assembly.DefineDynamicModule("Agent").DefineType("Agent", TypeAttributes.Public);
        type.AddInterfaceImplementation(server);
        type.DefineDefaultConstructor(MethodAttributes.Public);
        var method = type.DefineMethod("Run", MethodAttributes.Public | MethodAttributes.Virtual |
            MethodAttributes.NewSlot | MethodAttributes.Final, typeof(string), Type.EmptyTypes);
        var il = method.GetILGenerator();
        il.Emit(OpCodes.Ldstr, version);
        il.Emit(OpCodes.Ret);
        type.CreateType();
        assembly.Save(file);
    }

    [Fact]
    public async Task 更新文件复用未引用导出的路径_完整集合不混入提供方的映像()
    {
        if (await TestProcess.Fork(this)) return;
        var dir = Directory.CreateTempSubdirectory("aix-update-");
        try
        {
            var file = Path.Combine(dir.FullName, "slot.dll");
            File.Copy(Samples.B, file);
            using var owner = Assemblies.FromFiles([file]).CreateContext("provider", "SampleB");
            var export = owner.Export("SampleB");
            var initial = Assemblies.FromFiles([Samples.C]);
            ProcessAssemblies.Register(initial);
            Assert.Empty(initial.Plan("SampleC", export).Sources);

            File.Copy(Samples.Cv2, file, true);
            var pending = ProcessAssemblies.Active.Prepare([file]);
            File.Delete(file);
            Assert.True(pending.TryValidate());
            var next = pending.Assemblies;
            var plan = next.Plan("SampleC", export);
            Assert.Empty(plan.Sources);
            Assert.Null(next.Get("SampleB"));
            Assert.Same(next.Find("SampleC"), next.GetByFile(file));
            Assert.True(pending.TryPublish());
            Assert.Same(next, Assemblies.Current);
            using var context = plan.CreateContext("updated");
            Assert.Equal(AssemblyImage.Read(Samples.Cv2).Mvid, context.Require("SampleC").ManifestModule.ModuleVersionId);
            Assert.Equal("SampleB", owner.Require("SampleB").GetName().Name);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void 保留计划不阻止未选中的导出映像回收()
    {
        var (plan, image) = PlanWithoutProvider();
        for (var i = 0; i < 10 && image.IsAlive; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
        }
        Assert.False(image.IsAlive);
        GC.KeepAlive(plan);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (AssemblyPlan, WeakReference) PlanWithoutProvider()
    {
        var source = Assemblies.FromFiles([Samples.B]);
        using var owner = source.CreateContext("provider", "SampleB");
        var plan = Assemblies.FromFiles([Samples.C]).Plan("SampleC", owner.Export("SampleB"));
        return (plan, new WeakReference(source.Find("SampleB")));
    }
}
