using Aix.Logging.Options;
using Microsoft.Extensions.Logging;

namespace Aix.Logging;

/// <summary>
///     进程级的日志把手：宿主启动时 <see cref="Config" /> 建一次工厂（全进程唯一），
///     各处 <see cref="Create" /> 按名字拿 logger，退出时 <see cref="Dispose" /> 写完剩余日志再关输出。
///     运行时调级别也从这里进：<see cref="SetLevel(Level)" />、<see cref="SetLevel(string, Level)" />、
///     <see cref="ClearLevel(string)" />、<see cref="GetLevel(string)" /> 直接转发给工厂。
///     建和释放的编排归宿主（Hosting）：最先 Config、最后 Dispose。
///     没释放时 Config 只能调一次，再调直接抛错——多半是编排写错了，比默默沿用第一份配置好；
///     Dispose 把门面退回未配置状态：之后的 Create 抛错（而不是拿到写不出去的 logger 静默丢日志），Config 可以重来。
///     不叫 Logging 或 Log：前者会被命名空间 Aix.Logging 自己的名字挡住（调用方解析不到），
///     后者与 Proto.Log 在同时 using Proto 的文件里撞名。
/// </summary>
public static class Logger
{
    // 配置文件中的 section 名
    public const string ConfigName = "logging";
    private static LogFactory? _factory;

    public static void Config(RootOptions options)
    {
        // 先查再建：LogFactory 配了文件会当场写第一行，先建后查会在构造函数里先炸 IOException，把这里的报错挡住
        if (Volatile.Read(ref _factory) is not null)
            throw new InvalidOperationException("Logger.Config called more than once");

        var created = new LogFactory(options);
        if (Interlocked.CompareExchange(ref _factory, created, null) is null) return;
        created.Dispose();
        throw new InvalidOperationException("Logger.Config called more than once");
    }

    public static ILogger Create(string key)
    {
        return Factory().CreateLogger(key);
    }

    /// <summary>调全局默认级别，改完下一次日志调用就生效。</summary>
    /// <param name="level">新的默认级别。</param>
    public static void SetLevel(Level level)
    {
        Factory().SetLevel(level);
    }

    /// <summary>
    ///     给一个类别名加一条或改一条级别条目，按点号前缀作用、最长的赢——和 [logging.level] 同一套规则。
    ///     名字带实例号（如 Game.Room.room-5）就是按实例调，只影响这一个实例。
    /// </summary>
    /// <param name="name">类别名，或带实例号的全名。</param>
    /// <param name="level">该名字的级别。</param>
    public static void SetLevel(string name, Level level)
    {
        Factory().SetLevel(name, level);
    }

    /// <summary>删掉一条运行时加的条目，回落到配置文件里写的级别；配置也没配就回落默认。</summary>
    /// <param name="name">当初用 <see cref="SetLevel(string, Level)" /> 改过的名字。</param>
    public static void ClearLevel(string name)
    {
        Factory().ClearLevel(name);
    }

    /// <summary>查一个名字当前生效的级别（配置与运行时改动算完后的结果）。</summary>
    /// <param name="name">类别名，或带实例号的全名。</param>
    public static Level GetLevel(string name)
    {
        return Factory().GetLevel(name);
    }

    public static void Dispose()
    {
        Interlocked.Exchange(ref _factory, null)?.Dispose();
    }

    private static LogFactory Factory()
    {
        return Volatile.Read(ref _factory)
               ?? throw new InvalidOperationException("Logger is used before Logger.Config");
    }
}
