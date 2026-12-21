using System.Collections.Concurrent;
using Aix.Logging.Options;
using Microsoft.Extensions.Logging;

namespace Aix.Logging;

public static class LoggerFactory
{
    // 配置文件里日志配置的段名，即 [logging]。
    public const string ConfigName = "logging";

    // 默认行格式：没配 template 时的输出模板。LoggerFactory.Config 之前的出厂默认控制台输出也用它，
    // 所以配置前后的日志行格式连续。
    // 行首时间写成 年.月日.时分.秒加三位小数（毫秒），如 2026.1215.1430.05123（2026 年 12 月 15 日 14:30:05.123）。
    // 格式串大小写有别：MM 是月、mm 是分，HH 是 24 小时制、hh 是 12 小时制，fff 是毫秒。
    public const string DefaultTemplate =
        "{Timestamp:yyyy.MMdd.HHmm.ssfff} [{Level:u3}] {SourceContext}: {Message:l}{NewLine}{Exception}";

    // Config 与 Dispose 都在这把锁里换管道；换管道本身用 Interlocked.Exchange，读的一侧不用锁
    private static readonly Lock Gate = new();
    private static readonly ConcurrentDictionary<string, GatedLogger> Loggers = new(StringComparer.Ordinal);

    // 出厂自带默认控制台管道（Info 及以上、同步写到标准输出）
    private static LogPipeline _pipeline = LogPipeline.CreateDefault();

    // Config 成功过一次就置位，直到 Dispose 才允许再 Config
    private static bool _configured;

    internal static LogPipeline Pipeline => Volatile.Read(ref _pipeline);

    // 按配置切换到正式日志管道；没 Dispose 之前只能调一次，再调直接抛错。
    // 配置不合法（如默认级别写成 none、模板为空或缺少 {Message}）或底层输出初始化失败时直接抛错，
    // 原有管道保持不变。
    // 没传 provider 时用内置控制台实现（按 template 渲染，但不写文件：配了 file.path 直接报错）。
    // 传入的 provider 由工厂负责释放：配置失败时立即释放，成功后随管道释放。
    public static void Config(ILoggerOptions options, ILoggerProvider? provider = null)
    {
        LogPipeline old;
        try
        {
            lock (Gate)
            {
                if (_configured)
                    throw new InvalidOperationException("LoggerFactory.Config called more than once");

                // 新管道建好之前不碰现有管道：建失败直接抛出
                var next = new LogPipeline(options, provider);
                old = Interlocked.Exchange(ref _pipeline, next);
                _configured = true;
            }
        }
        catch
        {
            provider?.Dispose();
            throw;
        }

        old.Dispose();
    }

    // 用类型短名作为日志类别。
    public static ILogger Create<T>()
    {
        return Create(typeof(T).Name);
    }

    // 按名字拿一个 logger；同一个名字每次拿到的是同一个对象，拿一次存成字段重复用。
    // 名字本身区分大小写（Game.Lobby 和 game.lobby 是两个 logger），只有按名字匹配级别时不分大小写。
    // 类别名，如 Game.Lobby；[logging.level] 和运行时调级别都按它匹配，带上实例号就能按实例调。
    // ReSharper disable once MemberCanBePrivate.Global
    public static ILogger Create(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Loggers.GetOrAdd(name, static category => new GatedLogger(category));
    }

    // 调全局默认级别，改完下一次日志调用就生效。不能传 None（那等于全关），传了直接抛错。
    public static void SetLevel(Level level)
    {
        Pipeline.Levels.SetDefaultLevel(level);
    }

    // 给一个类别名加一条或改一条级别条目，按点号前缀作用、最长的赢——和 [logging.level] 同一套规则。
    // 名字带实例号（如 Game.Room.room-5）就是按实例调，只影响这一个实例。
    public static void SetLevel(string name, Level level)
    {
        RequireName(name);
        Pipeline.Levels.SetLevel(name, level);
    }

    /// <summary>删掉一条运行时加的条目，回落到配置文件里写的级别；配置也没配就回落默认。</summary>
    /// <param name="name">当初用 <see cref="SetLevel(string, Level)" /> 改过的名字。</param>
    public static void ClearLevel(string name)
    {
        RequireName(name);
        Pipeline.Levels.ClearLevel(name);
    }

    /// <summary>查一个名字当前生效的级别（配置与运行时改动算完后的结果）。</summary>
    /// <param name="name">类别名，或带实例号的全名。</param>
    public static Level GetLevel(string name)
    {
        RequireName(name);
        return Pipeline.Levels.EffectiveLevel(name);
    }

    /// <summary>
    ///     各消息模板从当前管道启用以来写了多少条日志，多的排前面——按量优化日志（删哪条、调哪个级别）看它。
    ///     凡是走这条日志管道、按模板写的都计数（短名方法、直写 Log 的模板重载）；级别没开被拦下的不计。
    /// </summary>
    public static IReadOnlyList<(string Template, long Count)> TemplateStats()
    {
        return Pipeline.Templates.Snapshot();
    }

    /// <summary>关闭当前输出管道并退回默认控制台状态，进程退出前最后调用。</summary>
    public static void Dispose()
    {
        LogPipeline old;
        lock (Gate)
        {
            old = Interlocked.Exchange(ref _pipeline, LogPipeline.CreateDefault());
            _configured = false;
        }

        old.Dispose();
    }

    private static void RequireName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Level name must not be null or whitespace.", nameof(name));
    }
}
