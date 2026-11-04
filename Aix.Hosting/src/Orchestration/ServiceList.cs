namespace Aix.Hosting.Orchestration;

// 服务桶的清单,经 Orchestration.Services(s => ...) 的 s 递到手上:
//   s.Add("game.Agent", "game.Alliance");   // 纯字符串直接装(隐式转换成条目)
//   s.Add("login.Gate".Args(7777));         // 混着条目糖装也行
//   s.Remove("game.Agent");                 // 摘掉一个
public sealed class ServiceList
{
    private readonly List<ServiceEntry> _entries = [];

    // 装条目(params + 隐式转换:纯字符串和 .Depends/.Args 条目可以混在一串里)
    public void Add(params ServiceEntry[] items)
    {
        foreach (var item in items) _entries.Add(item);
    }

    // 摘掉一个 kind;清单里没有 = 写错了,当场报
    public void Remove(string kind)
    {
        if (_entries.RemoveAll(entry => entry.Kind == kind) == 0)
            throw new Exception($"cannot remove '{kind}': not in the list");
    }

    // 清单的只读视图
    public IReadOnlyList<ServiceEntry> Entries => _entries;
}
