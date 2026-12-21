using Aix.Service;

namespace Aix.Hosting.Orchestration;

// 服务桶的清单,经 Orchestration.Services(s => ...) 的 s 递到手上:
//   s.Add<Agent>();                                  // 类型直装,最常用
//   s.Add("game.Agent", "game.Alliance");            // 纯字符串直接装(隐式转换成条目)
//   s.Add("game.Agent", depends: ["game.Account"]);  // 条目级补依赖(替换声明)
//   s.Remove("game.Agent");                          // 摘掉一个
public sealed class ServiceList
{
    private readonly List<ServiceEntry> _entries = [];

    // 类型直装(services.AddSingleton<T> 同款形状):kind 从 [ServiceDescriptor] 特性读,
    // 类改名/删类在编排器这边编译期就红;要条目级补充上具名参数。
    // 类型只在这次调用里经手,清单里落下的还是字符串,不钉业务程序集
    public void Add<T>(string[]? depends = null, long? weight = null)
    {
        _entries.Add(new ServiceEntry(ServiceDescriptor.Resolve(typeof(T)).Kind) { Depends = depends, Weight = weight });
    }

    // 装条目(params + 隐式转换:纯字符串可以装一串)
    // 裸 Add(null) 会走到这里的普通形(可选参数让位规则),门口给个可读报错,别等 foreach 里炸
    public void Add(params ServiceEntry[] items)
    {
        if (items is null) throw new ArgumentNullException(nameof(items));
        foreach (var item in items) _entries.Add(item);
    }

    // 装一个带条目级补充的:具名参数,要哪个写哪个
    public void Add(string kind, string[]? depends = null, long? weight = null)
    {
        _entries.Add(new ServiceEntry(kind) { Depends = depends, Weight = weight });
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
