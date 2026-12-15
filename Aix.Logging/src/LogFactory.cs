using System.Collections.Concurrent;
using Aix.Logging.Options;
using Microsoft.Extensions.Logging;

namespace Aix.Logging;

/// <summary>
/// 进程内日志工厂：持有当前生效的 <see cref="LogPipeline"/> 与按类别名缓存的 <see cref="GatedLogger"/>。
/// 进程级的那一份由 <see cref="Logger"/> 门面持有，业务代码不直接碰它。
/// 切换管道不会替换已发出去的 <see cref="GatedLogger"/> 引用，下一次写日志或检查级别时自动切到新管道。
/// </summary>
internal sealed class LogFactory : IDisposable
{
    // Config 与 Dispose 都在这把锁里换管道；换管道本身用 Interlocked.Exchange，读的一侧不用锁
    private readonly Lock _gate = new();
    private readonly ConcurrentDictionary<string, GatedLogger> _loggers = new(StringComparer.Ordinal);

    // 出厂自带默认控制台管道（Info 及以上、同步写到标准输出）
    private LogPipeline _pipeline = LogPipeline.CreateDefault();

    // Config 成功过一次就置位，直到 Dispose 才允许再 Config
    private bool _configured;

    internal LogPipeline Pipeline => Volatile.Read(ref _pipeline);

    /// <summary>取一个按类别写日志的 <see cref="ILogger"/>；同一类别每次拿到的是同一个对象。</summary>
    public ILogger CreateLogger(string categoryName)
    {
        ArgumentNullException.ThrowIfNull(categoryName);
        return _loggers.GetOrAdd(categoryName, static (name, self) => new GatedLogger(name, self), this);
    }

    /// <summary>
    ///     按配置切换到正式日志管道；配置不合法（如默认级别写成 none、模板为空或缺少 {Message}）
    ///     或底层输出初始化失败时直接抛错，原有管道保持不变，可以改完再 Config。
    ///     没传 <paramref name="provider" /> 时用内置控制台实现。
    ///     传进来的实例从此归工厂所有：管道建好之前工厂不碰它，所以抛错时还没人持有它，由这里替调用方释放——
    ///     它是调用方在进本方法之前建好的，可能已经开了文件、起了线程。
    /// </summary>
    public void Config(ILoggerOptions options, ILoggerProvider? provider)
    {
        LogPipeline next, old;
        try
        {
            lock (_gate)
            {
                if (_configured)
                    throw new InvalidOperationException("Logger.Config called more than once");

                // 新管道建好之前不碰现有管道：建失败直接抛出
                next = new LogPipeline(options, provider);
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

    /// <summary>关闭当前输出管道并退回出厂默认控制台管道。</summary>
    public void Dispose()
    {
        LogPipeline old;
        lock (_gate)
        {
            old = Interlocked.Exchange(ref _pipeline, LogPipeline.CreateDefault());
            _configured = false;
        }

        old.Dispose();
    }

    public IReadOnlyList<(string Template, long Count)> TemplateStats()
    {
        return Pipeline.Templates.Snapshot();
    }

    public void SetLevel(Level level)
    {
        Pipeline.Levels.SetDefaultLevel(level);
    }

    public void SetLevel(string name, Level level)
    {
        RequireName(name);
        Pipeline.Levels.SetLevel(name, level);
    }

    public void ClearLevel(string name)
    {
        RequireName(name);
        Pipeline.Levels.ClearLevel(name);
    }

    public Level GetLevel(string name)
    {
        RequireName(name);
        return Pipeline.Levels.EffectiveLevel(name);
    }

    private static void RequireName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Level name must not be null or whitespace.", nameof(name));
    }
}
