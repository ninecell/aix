namespace Aix.Core.Service;

// 编排清单里 kind 的编译期安全写法:Kind.Of<Agent>() 读 [Service(Kind)] 拿串,
// 类改名/删类在编排器这边编译期就红,串永远跟特性单一事实源。
// 只在编排器里经手:落进清单的是字符串,不收藏 Type,不钉业务程序集(热更纪律:经手可以收藏不行)
public static class Kind
{
    public static string Of<T>()
    {
        return Meta.Resolve<T>().Kind;
    }
}
