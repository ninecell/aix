using System.Runtime.Loader;
using Aix.Core;
using Xunit;

namespace Aix.Service.Tests;

public sealed class TransferTests : IDisposable
{
    private readonly AssemblyLoadContext _old = new("old", isCollectible: true);
    private readonly AssemblyLoadContext _next = new("next", isCollectible: true);

    public void Dispose()
    {
        _old.Unload();
        _next.Unload();
    }

    // 同一份样例代码在两个环境中各装一份，只有 Service 和 StatefulAttribute 等契约共享。
    private static Type Load<T>(AssemblyLoadContext context)
    {
        var assembly = context.LoadFromAssemblyPath(typeof(T).Assembly.Location);
        return assembly.GetType(typeof(T).FullName ?? throw new InvalidOperationException(), true)
               ?? throw new TypeLoadException();
    }

    private static Service Create(Type type) => Activator.CreateInstance(type) as Service
        ?? throw new InvalidOperationException($"Invalid service: {type}");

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

    [Fact]
    public void 循环类型即使当前值为空也在准备期拒绝并标明路径()
    {
        var source = Create(Load<Recursive>(_old));
        var target = Load<Recursive>(_next);
        var error = Assert.Throws<InvalidOperationException>(() => source.MigrateTo(target));
        Assert.Contains("Cycle", error.Message);
        Assert.Contains("Root.Child", error.Message);
    }

    [Fact]
    public void 子类型缺少无参构造时标明成员路径()
    {
        var source = Create(Load<NoDefaultConstructor>(_old));
        var target = Load<NoDefaultConstructor>(_next);
        var error = Assert.Throws<InvalidOperationException>(() => source.MigrateTo(target));
        Assert.Contains("parameterless constructor", error.Message);
        Assert.Contains("Profile.Entry", error.Message);
    }

    [Fact]
    public void 私有元素的集合不能按普通对象递归复制()
    {
        var source = Create(Load<CollectionState>(_old));
        var target = Load<CollectionState>(_next);
        var error = Assert.Throws<InvalidOperationException>(() => source.MigrateTo(target));
        Assert.Contains("Profile.Items", error.Message);
    }

    private sealed class Recursive : Service
    {
        [Stateful(Id = 1)] public Node Root { get; set; } = new();
    }

    private sealed class Node
    {
        [Stateful(Id = 1)] public Node? Child { get; set; }
    }

    private sealed class NoDefaultConstructor : Service
    {
        [Stateful(Id = 1)] public Record Profile { get; set; } = new();
    }

    private sealed class Record
    {
        [Stateful(Id = 1)] public Entry Entry { get; set; } = new(17);
    }

    private sealed record Entry(int Score);

    private sealed class CollectionState : Service
    {
        [Stateful(Id = 1)] public Bag Profile { get; set; } = new();
    }

    private sealed class Bag
    {
        [Stateful(Id = 1)] public List<OldItem> Items { get; set; } = [];
    }

    private sealed class Before : Service
    {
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

        public override string ToString() => _reads.ToString();
    }

    private sealed class Compatible : Service
    {
        [Stateful(Id = 1)] public Pair<CompatibleItem> Profile { get; set; } = new();

        public override string ToString() =>
            $"{Profile.Left.Count}/{Profile.Left.Removed}/{Profile.Left.Added}/{Profile.Right is null}";
    }

    private sealed class CompatibleItem
    {
        [Stateful(Id = 1)] public int Count { get; set; }
        [Stateful(Id = 2)] public int Removed { get; set; }
        [Stateful(Id = 3)] public int Added { get; set; } = 42;
    }

    private sealed class After : Service
    {
        [Stateful(Id = 1)] public Pair<NewItem> Profile { get; set; } = new();
    }

    private sealed class Pair<T> where T : new()
    {
        [Stateful(Id = 1)] public T Left { get; set; } = new();
        [Stateful(Id = 2)] public T? Right { get; set; }
    }

    private sealed class OldItem
    {
        [Stateful(Id = 1)] public int Count { get; set; } = 17;
        [Stateful(Id = 2)] public int Removed { get; set; } = 23;
    }

    private sealed class NewItem
    {
        [Stateful(Id = 1)] public string Count { get; set; } = "";
    }
}
