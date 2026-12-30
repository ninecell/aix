using System.Runtime.Loader;
using Aix.Core;
using Xunit;

namespace Aix.Service.Tests;

// 验证跨程序集版本迁移嵌套状态时，能否在复制前发现问题并指出具体成员。
public sealed class TransferTests : IDisposable
{
    // 加载迁移前的样例类型。
    private readonly AssemblyLoadContext _old = new("old", isCollectible: true);
    // 独立加载迁移目标，使同名类型也能代表不同版本。
    private readonly AssemblyLoadContext _next = new("next", isCollectible: true);

    // 释放本次测试使用的两个加载上下文。
    public void Dispose()
    {
        _old.Unload();
        _next.Unload();
    }

    // 在指定上下文中重新加载样例类型。
    // 说明：两个版本使用同一份程序集文件，但只有 Service、StatefulAttribute 等契约类型需要共享。
    private static Type Load<T>(AssemblyLoadContext context)
    {
        var assembly = context.LoadFromAssemblyPath(typeof(T).Assembly.Location);
        return assembly.GetType(typeof(T).FullName ?? throw new InvalidOperationException(), true)
               ?? throw new TypeLoadException();
    }

    // 从指定版本的样例类型创建服务对象。
    private static Service Create(Type type) => Activator.CreateInstance(type) as Service
        ?? throw new InvalidOperationException($"Invalid service: {type}");

    // 左右成员共用子计划，右侧又恰好为空。两条路径都应出现在诊断中，且失败前不应读取源属性。
    [Fact]
    public void 子成员删除和类型变化必须拒绝迁移_同一子计划的每条路径都要报告()
    {
        var source = Create(Load<Before>(_old));
        var target = Load<After>(_next);
        var error = Assert.Throws<InvalidOperationException>(() => source.MigrateTo(target));
        var plan = Transfer.GetPlan(source.GetType(), target);
        Assert.False(plan.CanCopy);
        Assert.Throws<InvalidOperationException>(() => plan.Copy(source));
        Assert.Equal("0", source.ToString());
        Assert.DoesNotContain("Profile", plan.Copied);
        foreach (var path in new[] { "Profile.Left", "Profile.Right" })
        {
            Assert.Contains(path + ".Removed", plan.Dropped);
            Assert.Contains(plan.Incompatible, reason => reason.StartsWith(path + ".Count:"));
            Assert.Contains(path + ".Removed", error.Message);
            Assert.Contains(path + ".Count", error.Message);
        }
    }

    // 通过新旧对象各自的输出，区分复制的值、新增字段的初始值、空引用和源属性读取次数。
    [Fact]
    public void 嵌套兼容时复制值_保留空引用与新增默认值_只读取源属性一次()
    {
        var source = Create(Load<Before>(_old));
        var target = Load<Compatible>(_next);
        var plan = Transfer.GetPlan(source.GetType(), target);
        Assert.True(plan.CanCopy);
        Assert.Contains("Profile.Left.Added", plan.Defaulted);
        Assert.Contains("Profile.Right.Added", plan.Defaulted);
        var next = source.MigrateTo(target);
        Assert.Equal("17/23/42/True", next.ToString());
        Assert.Equal("1", source.ToString());
    }

    // 让 Child 保持为空，排除遍历实际对象时才发现循环的可能。
    [Fact]
    public void 循环类型即使当前值为空也在准备期拒绝并标明路径()
    {
        var source = Create(Load<Recursive>(_old));
        var target = Load<Recursive>(_next);
        var error = Assert.Throws<InvalidOperationException>(() => source.MigrateTo(target));
        Assert.Contains("Cycle", error.Message);
        Assert.Contains("Root.Child", error.Message);
    }

    // 只有嵌套的 Entry 需要构造参数，报错应能直接定位到它，而不是只列出外层服务。
    [Fact]
    public void 子类型缺少无参构造时标明成员路径()
    {
        var source = Create(Load<NoDefaultConstructor>(_old));
        var target = Load<NoDefaultConstructor>(_next);
        var error = Assert.Throws<InvalidOperationException>(() => source.MigrateTo(target));
        Assert.Contains("parameterless constructor", error.Message);
        Assert.Contains("Profile.Entry", error.Message);
    }

    // 即使列表为空，元素类型也属于不同版本，不能只根据当前内容判断是否可复制。
    [Fact]
    public void 私有元素的集合不能按普通对象递归复制()
    {
        var source = Create(Load<CollectionState>(_old));
        var target = Load<CollectionState>(_next);
        var error = Assert.Throws<InvalidOperationException>(() => source.MigrateTo(target));
        Assert.Contains("Profile.Items", error.Message);
    }

    // 提供包含递归声明的服务状态。
    private sealed class Recursive : Service
    {
        [Stateful(Id = 1)] public Node Root { get; set; } = new();
    }

    // 用可为空的子节点区分类型循环和实际对象循环。
    private sealed class Node
    {
        [Stateful(Id = 1)] public Node? Child { get; set; }
    }

    // 模拟嵌套成员缺少公共无参构造函数的服务。
    private sealed class NoDefaultConstructor : Service
    {
        [Stateful(Id = 1)] public Record Profile { get; set; } = new();
    }

    // 将构造限制放到第二层，便于检查错误路径。
    private sealed class Record
    {
        [Stateful(Id = 1)] public Entry Entry { get; set; } = new(17);
    }

    // 要求创建时传入分数，不提供无参构造函数。
    private sealed record Entry(int Score);

    // 提供包含跨版本元素集合的状态。
    private sealed class CollectionState : Service
    {
        [Stateful(Id = 1)] public Bag Profile { get; set; } = new();
    }

    // 用空列表检验迁移是否依据声明类型。
    private sealed class Bag
    {
        [Stateful(Id = 1)] public List<OldItem> Items { get; set; } = [];
    }

    // 提供迁移源并记录读取状态的次数。
    private sealed class Before : Service
    {
        // 统计 Profile 的读取次数，用于识别重复求值。
        private int _reads;

        [Stateful(Id = 1)]
        public Pair<OldItem> Profile
        {
            get
            {
                _reads++;
                return field;
            }
            set;
        } = new();

        // 返回源属性读取次数，避免观察结果时再次读取属性。
        public override string ToString() => _reads.ToString();
    }

    // 提供保留旧成员并增加新成员的目标版本。
    private sealed class Compatible : Service
    {
        [Stateful(Id = 1)] public Pair<CompatibleItem> Profile { get; set; } = new();

        // 依次报告两个旧值、新增成员的值和右侧是否为空。
        public override string ToString() =>
            $"{Profile.Left.Count}/{Profile.Left.Removed}/{Profile.Left.Added}/{Profile.Right is null}";
    }

    // 在旧数据结构上增加带初始值的状态。
    private sealed class CompatibleItem
    {
        [Stateful(Id = 1)] public int Count { get; set; }
        [Stateful(Id = 2)] public int Removed { get; set; }
        [Stateful(Id = 3)] public int Added { get; set; } = 42;
    }

    // 提供同时删除成员和更改成员类型的目标版本。
    private sealed class After : Service
    {
        [Stateful(Id = 1)] public Pair<NewItem> Profile { get; set; } = new();
    }

    // 让两个成员使用相同的声明类型，但只给左侧赋值。
    private sealed class Pair<T> where T : new()
    {
        [Stateful(Id = 1)] public T Left { get; set; } = new();
        [Stateful(Id = 2)] public T? Right { get; set; }
    }

    // 为两个旧成员提供容易辨认的初始值。
    private sealed class OldItem
    {
        [Stateful(Id = 1)] public int Count { get; set; } = 17;
        [Stateful(Id = 2)] public int Removed { get; set; } = 23;
    }

    // 将 Count 改为字符串并删除 Removed，触发两种不同的迁移错误。
    private sealed class NewItem
    {
        [Stateful(Id = 1)] public string Count { get; set; } = "";
    }
}
