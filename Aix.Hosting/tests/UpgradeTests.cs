using System.Reflection;
using Xunit;

using Aix.Hosting.Loading;

namespace Aix.Hosting.Tests;

// Registry.Upgrade: 换版单位 = 被换 dll 的上行闭包(所有直接间接引用它的)
// 换 B 连带引用它的 A 一起换新重绑; Commit 退役旧 ALC / Rollback 名册翻回
public class UpgradeTests
{
    public UpgradeTests()
    {
        Samples.RequireAll();
    }

    private static void LoadApps(params string[] files)
    {
        Registry.Clear();
        AppLoader.Load([], files);
    }

    // 反射调 SampleA.Alpha.UseBeta: 只有真跑到这一步, 运行时才会经新 ALC 的快照解析 SampleB,
    // "新 A 绑到了新 B"才算证出来(装载本身零解析, 看装载结果看不出绑定)
    private static string InvokeUseBeta(Assembly asmA)
    {
        var alpha = Activator.CreateInstance(asmA.GetType("SampleA.Alpha")!);
        return (string)asmA.GetType("SampleA.Alpha")!.GetMethod("UseBeta")!.Invoke(alpha, null)!;
    }

    // 反射调 SampleA.Alpha.BetaAssembly: 拿"新 A 视角解析到的 SampleB 实例"。
    // UseBeta 的返回串在换版前后一个样(样例只有一个版本), 钉不住"绑的是哪一份 B",
    // 得靠它和名册里的实例 Assert.Same 才算数
    private static Assembly InvokeBetaAssembly(Assembly asmA)
    {
        var alpha = Activator.CreateInstance(asmA.GetType("SampleA.Alpha")!);
        return (Assembly)asmA.GetType("SampleA.Alpha")!.GetMethod("BetaAssembly")!.Invoke(alpha, null)!;
    }

    [Fact]
    public void 热更_换B_上行闭包连着A一起换()
    {
        LoadApps(Samples.A, Samples.B);
        var oldAlcA = Registry.Running["SampleA"];
        var oldAlcB = Registry.Running["SampleB"];

        var handle = Registry.Upgrade([Samples.B]);

        // 闭包 = 被换的 B + 引用它的 A, 两个都换了新 ALC
        // (A 没换文件, 但按名册里的原路径重装, 重新绑到新 B——"热更底层才连带换上层")
        var names = handle.NewAssemblies.Select(a => a.GetName().Name).OrderBy(n => n).ToList();
        Assert.Equal(["SampleA", "SampleB"], names);
        Assert.NotSame(oldAlcA, Registry.Running["SampleA"]);
        Assert.NotSame(oldAlcB, Registry.Running["SampleB"]);

        // 绑定证据: 新 A 视角解析到的 SampleB == 名册里的新 B(同一个实例);
        // 新 A 调 B 也照常通(快照路由真走到)
        var asmA = Registry.Running["SampleA"].Assemblies.Single();
        Registry.TryGet("SampleB", out var newB);
        Assert.Same(newB, InvokeBetaAssembly(asmA));
        Assert.Equal("alpha-beta", InvokeUseBeta(asmA));

        handle.Commit();
        // 退役的是闭包里两个旧 ALC
        Assert.Contains(oldAlcA, Registry.Retired);
        Assert.Contains(oldAlcB, Registry.Retired);
    }

    [Fact]
    public void 热更_只换A_下层B不动()
    {
        LoadApps(Samples.A, Samples.B);
        var alcB = Registry.Running["SampleB"];

        var handle = Registry.Upgrade([Samples.A]);

        // 闭包只有 A 自己: 热更上层不碰下层, B 的 ALC 原封不动
        Assert.Equal(["SampleA"], handle.NewAssemblies.Select(a => a.GetName().Name));
        Assert.Same(alcB, Registry.Running["SampleB"]);

        handle.Commit();
        Assert.DoesNotContain(alcB, Registry.Retired);
    }

    [Fact]
    public void 热更_回滚_名册翻回旧实例()
    {
        LoadApps(Samples.C);
        Registry.TryGet("SampleC", out var oldAsm);
        var oldAlc = Registry.Running["SampleC"];

        var handle = Registry.Upgrade([Samples.C]);

        handle.Rollback();

        // 名册翻回旧实例(旧 ALC 从未退役, 一直活着, 零成本);
        // 回滚丢弃的新 ALC 也挂退役表等 GC——泄漏巡检对它们不该失明
        Registry.TryGet("SampleC", out var asm);
        Assert.Same(oldAsm, asm);
        Assert.Same(oldAlc, Registry.Running["SampleC"]);
        Assert.DoesNotContain(oldAlc, Registry.Retired);
    }

    [Fact]
    public void 热更_新增dll_闭包只有它自己()
    {
        LoadApps(Samples.A, Samples.B);

        // C 没人引用: 闭包就是 C 自己, 已有的不动
        var handle = Registry.Upgrade([Samples.C]);
        Assert.Equal(["SampleC"], handle.NewAssemblies.Select(a => a.GetName().Name));

        handle.Commit();
        Assert.True(Registry.TryGet("SampleC", out _));
        Assert.True(Registry.TryGet("SampleA", out _));
    }

    [Fact]
    public void 热更_lib程序集_拒绝()
    {
        Registry.Clear();
        try
        {
            AppLoader.Load([Samples.C], []);
            var e = Assert.ThrowsAny<Exception>(() => Registry.Upgrade([Samples.C]));
            Assert.Contains("not reloadable", e.Message);
        }
        finally
        {
            Registry.Clear();
        }
    }
}
