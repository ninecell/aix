using System.Collections.Concurrent;
using Aix.Logging.Options;
using Microsoft.Extensions.Logging;

namespace Aix.Logging;

// 按类别提供日志记录器，统一管理日志输出、级别和模板统计。
// 说明：默认只向控制台输出 Info 及以上级别的日志。切换配置后，已有记录器自动使用新的输出和级别。
public static class LoggerFactory
{
    // 配置文件里日志配置的段名，即 [logging]。
    public const string ConfigName = "logging";

    // 未指定输出格式时使用的日志模板，配置前的控制台也使用它。
    // 说明：时间按年、月日、时分、秒和毫秒分组，末尾三位是毫秒。
    public const string DefaultTemplate =
        "{Timestamp:yyyy.MMdd.HHmm.ssfff} [{Level:u3}] {SourceContext}: {Message:l}{NewLine}{Exception}";

    // 防止配置和释放同时切换日志输出。
    private static readonly Lock Gate = new();
    // 按区分大小写的类别名缓存日志记录器。
    private static readonly ConcurrentDictionary<string, GatedLogger> Loggers = new(StringComparer.Ordinal);

    // 当前生效的日志管道，初始时把 Info 及以上级别的日志同步写到标准输出。
    private static LogPipeline _pipeline = LogPipeline.CreateDefault();

    // 是否已成功应用配置，释放后才允许重新配置。
    private static bool _configured;

    // 返回当前生效的日志管道。
    internal static LogPipeline Pipeline => Volatile.Read(ref _pipeline);

    // 应用日志配置并切换输出。
    // 说明：未指定 provider 时使用内置控制台，此时不能配置文件路径。
    // 注意：配置成功后必须先调用 Dispose 才能再次配置。配置无效或初始化失败时抛出异常，原有输出不变。
    // 注意：工厂会在配置失败时立即释放传入的 provider，成功时在 Dispose 中释放。不要再次传入正在使用的实例。
    public static void Config(ILoggerOptions options, ILoggerProvider? provider = null)
    {
        LogPipeline old;
        try
        {
            lock (Gate)
            {
                if (_configured)
                    throw new InvalidOperationException("LoggerFactory.Config called more than once");

                // 先建好新管道，避免初始化失败影响现有输出。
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

    // 用类型 T 的短名作为日志类别，便于按类设置日志级别。
    // 注意：类别不包含命名空间，同名类型共用一个记录器。
    public static ILogger Create<T>()
    {
        return Create(typeof(T).Name);
    }

    // 按类别名创建或复用日志记录器，用于按该类别的级别设置过滤日志。
    // 说明：同名调用返回同一实例，切换配置后不需要重新获取。
    // 注意：类别名区分大小写，但匹配日志级别时不区分大小写。
    // ReSharper disable once MemberCanBePrivate.Global
    public static ILogger Create(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Loggers.GetOrAdd(name, static category => new GatedLogger(category));
    }

    // 设置默认日志级别，从下一次日志调用起生效。
    // 注意：只允许 Trace 到 Fatal，传入 None 或无效值会抛出异常。
    public static void SetLevel(Level level)
    {
        Pipeline.Levels.SetDefaultLevel(level);
    }

    // 设置指定类别及其子类别的最低日志级别。
    // 说明：按点号分段匹配，最长的前缀优先。相同前缀下，运行时设置优先于配置。
    // 说明：设为 None 可关闭匹配该规则的日志，不影响有更具体规则的子类别。
    public static void SetLevel(string name, Level level)
    {
        RequireName(name);
        Pipeline.Levels.SetLevel(name, level);
    }

    /// <summary>清除指定类别的运行时级别设置，重新按其余规则匹配。</summary>
    /// <param name="name">通过 <see cref="SetLevel(string, Level)" /> 设置过级别的类别名。</param>
    public static void ClearLevel(string name)
    {
        RequireName(name);
        Pipeline.Levels.ClearLevel(name);
    }

    /// <summary>返回指定类别当前生效的最低日志级别。</summary>
    /// <param name="name">类别名，或带实例号的全名。</param>
    public static Level GetLevel(string name)
    {
        RequireName(name);
        return Pipeline.Levels.EffectiveLevel(name);
    }

    /// <summary>
    ///     按消息模板汇总日志出现的次数，用于查找频繁记录的消息。结果按次数从多到少排列。
    ///     说明：通过级别检查后、交给输出实现前按模板原文计数，次数相同按原文升序排列。切换管道后重新计数。
    ///     注意：没有原始消息模板的日志不计入统计，计数也不代表成功写入的条数。
    /// </summary>
    public static IReadOnlyList<(string Template, long Count)> TemplateStats()
    {
        return Pipeline.Templates.Snapshot();
    }

    /// <summary>
    ///     释放当前日志输出，恢复默认控制台输出并允许重新配置。
    ///     说明：已有记录器可继续使用，运行时设置的级别和模板统计会重置。
    /// </summary>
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

    // 检查类别名，未提供名称或名称只含空白时抛出异常。
    private static void RequireName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Level name must not be null or whitespace.", nameof(name));
    }
}
