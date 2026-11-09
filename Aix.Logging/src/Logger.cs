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
    /// <summary>配置文件里日志配置的段名，即 [logging]。</summary>
    public const string ConfigName = "logging";

    private static LogFactory? _factory;

    /// <summary>
    ///     按配置建好全进程唯一的日志工厂；进程启动时最先调一次，没 <see cref="Dispose" /> 之前再调直接抛错。
    ///     配置不对（如默认级别写成 none）或配了文件却写不进去，也直接抛错。
    /// </summary>
    /// <param name="options">日志配置；[logging] 段没写时宿主传自己那份默认（Aix.Hosting 里是 LoggerSection.Default）。</param>
    public static void Config(ILoggerOptions options)
    {
        // 先查再建：LogFactory 配了文件会当场写第一行，先建后查会在构造函数里先炸 IOException，把这里的报错挡住
        if (Volatile.Read(ref _factory) is not null)
            throw new InvalidOperationException("Logger.Config called more than once");

        var created = new LogFactory(options);
        if (Interlocked.CompareExchange(ref _factory, created, null) is null) return;
        created.Dispose();
        throw new InvalidOperationException("Logger.Config called more than once");
    }

    // create logger for type
    public static ILogger Create<T>()
    {
        return Create(typeof(T).Name);
    }

    /// <summary>
    ///     按名字拿一个 logger；同一个名字每次拿到的是同一个对象，拿一次存成字段重复用。
    ///     名字本身区分大小写（Game.Lobby 和 game.lobby 是两个 logger），只有按名字匹配级别时不分大小写。
    /// </summary>
    /// <param name="name">类别名，如 Game.Lobby；[logging.level] 和运行时调级别都按它匹配，带上实例号就能按实例调。</param>
    /// <returns>写日志用的 logger。</returns>
    public static ILogger Create(string name)
    {
        return Factory().CreateLogger(name);
    }

    /// <summary>调全局默认级别，改完下一次日志调用就生效。不能传 None（那等于全关），传了直接抛错。</summary>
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

    /// <summary>
    ///     各消息模板从启动以来写了多少条日志，多的排前面——按量优化日志（删哪条、调哪个级别）看它。
    ///     凡是走这条日志管道、按模板写的都计数（短名方法、直写 Log 的模板重载）；级别没开被拦下的不计。
    /// </summary>
    public static IReadOnlyList<(string Template, long Count)> TemplateStats()
    {
        return Factory().TemplateStats();
    }

    /// <summary>写完队列里剩下的日志再关闭输出，门面退回未配置状态；进程退出前最后调用。</summary>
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
