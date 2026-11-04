namespace Aix.Hosting.Orchestration;

// kind 字符串上的两个糖(扩展方法,不改 string 本身):
//   "game.Activity".Depends("game.Alliance")  条目级补依赖
//   "login.Gate".Args(7777)                   给服务传 args(Init 落地前存而不发,先记在条目上)
public static class KindSugar
{
    public static ServiceEntry Depends(this string kind, params string[] depends)
    {
        var entry = new ServiceEntry(kind);
        entry.Depends = depends;
        return entry;
    }

    public static ServiceEntry Args(this string kind, object? args)
    {
        var entry = new ServiceEntry(kind);
        entry.Args = args;
        return entry;
    }
}
