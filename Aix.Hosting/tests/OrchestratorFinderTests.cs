using Xunit;
using Aix.Hosting.Booting;
using Aix.Hosting.Orchestration;

namespace Aix.Hosting.Tests;

// 本文件住在 Aix.Hosting.Tests 下,外层 Aix.Hosting 的 Orchestration 命名空间
// 会把 using 进来的同名类型遮住(业务工程没这问题)。
// 别名写在命名空间声明里面、用 global:: 限定,解析时抢先一步把类型顶回来
using Orchestration = Aix.Hosting.Orchestration.Orchestration;

// OrchestratorFinder: 在已装载程序集的类型里找编排器,有且只有一个
// (从程序集取类型的那段由端到端测试覆盖,这里直测类型筛选规则)
public class OrchestratorFinderTests
{
    private sealed class Good : IOrchestrator
    {
        public Orchestration Orchestrate()
        {
            return new Orchestration();
        }
    }

    private sealed class Another : IOrchestrator
    {
        public Orchestration Orchestrate()
        {
            return new Orchestration();
        }
    }

    private sealed class NoCtor : IOrchestrator
    {
        private NoCtor()
        {
        }

        public Orchestration Orchestrate()
        {
            return new Orchestration();
        }
    }

    private abstract class AbstractOne : IOrchestrator
    {
        public abstract Orchestration Orchestrate();
    }

    private sealed class Generic<T> : IOrchestrator
    {
        public Orchestration Orchestrate()
        {
            return new Orchestration();
        }
    }

    [Fact]
    public void 恰好一个_造出实例()
    {
        var orchestrator = OrchestratorFinder.Find([typeof(Good)]);

        Assert.IsType<Good>(orchestrator);
    }

    [Fact]
    public void 一个都没有_报错()
    {
        var e = Assert.Throws<Exception>(() => OrchestratorFinder.Find([typeof(string), typeof(int)]));

        Assert.Contains("no IOrchestrator", e.Message);
    }

    [Fact]
    public void 两个_报错点名两边()
    {
        var e = Assert.Throws<Exception>(() => OrchestratorFinder.Find([typeof(Good), typeof(Another)]));

        Assert.Contains(typeof(Good).FullName!, e.Message);
        Assert.Contains(typeof(Another).FullName!, e.Message);
    }

    [Fact]
    public void 没有public无参构造_报错()
    {
        var e = Assert.Throws<Exception>(() => OrchestratorFinder.Find([typeof(NoCtor)]));

        Assert.Contains("no public parameterless constructor", e.Message);
    }

    [Fact]
    public void 抽象类和接口不算数()
    {
        // 只有抽象实现和接口本身时,一个都算不上
        var e = Assert.Throws<Exception>(() => OrchestratorFinder.Find([typeof(AbstractOne), typeof(IOrchestrator)]));

        Assert.Contains("no IOrchestrator", e.Message);
    }

    [Fact]
    public void 开放泛型_报错()
    {
        // 泛型编排器造不出实例,得报个明白话,不能漏到 Activator 抛反射细节
        var e = Assert.Throws<Exception>(() => OrchestratorFinder.Find([typeof(Generic<>)]));

        Assert.Contains("closed type", e.Message);
    }
}
