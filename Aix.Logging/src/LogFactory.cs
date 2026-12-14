using System.Collections.Concurrent;
using Aix.Logging.Options;
using Microsoft.Extensions.Logging;

namespace Aix.Logging;

/// <summary>
/// 进程内日志工厂：持有当前生效的 <see cref="LogPipeline"/>、按类别名缓存的 <see cref="GatedLogger"/>，
/// 以及登记的输出实现工厂。进程级的那一份由 <see cref="Logger"/> 门面持有，业务代码不直接碰它。
/// 切换管道不会替换已发出去的 <see cref="GatedLogger"/> 引用，下一次写日志或检查级别时自动切到新管道。
/// </summary>
internal sealed class LogFactory : IDisposable
{
    // 登记与配置只许走一条路，这两步在锁里判重；换管道本身用 Interlocked.Exchange，读的一侧不用锁
    private readonly Lock _gate = new();
    private readonly ConcurrentDictionary<string, GatedLogger> _loggers = new(StringComparer.Ordinal);

    // 出厂自带默认控制台管道（Info 及以上、同步写到标准输出）
    private LogPipeline _pipeline = LogPipeline.CreateDefault();

    // Logger.Register 登记的输出实现工厂；Dispose 之后保留，下次 Config 接着用
    private Func<ILoggerOptions, ILoggerProvider>? _registered;

    // Config 成功过一次就置位，直到 Dispose 才允许再 Config；_configuring 防工厂委托同线程重入 Config；
    // _everConfigured 记着历史上是否已经成功 Config 过，Dispose 后也不清除，确保 Register 只能在首次 Config 之前调
    private bool _configured;
    private bool _configuring;
    private bool _everConfigured;

    internal LogPipeline Pipeline => Volatile.Read(ref _pipeline);

    /// <summary>取一个按类别写日志的 <see cref="ILogger"/>；同一类别每次拿到的是同一个对象。</summary>
    public ILogger CreateLogger(string categoryName)
    {
        ArgumentNullException.ThrowIfNull(categoryName);
        return _loggers.GetOrAdd(categoryName, static (name, self) => new GatedLogger(name, self), this);
    }

    /// <summary>
    ///     登记输出实现的工厂；全进程只允许登记一次，并且必须在首次 <see cref="Config" /> 之前。
    ///     没登记时 <see cref="Config" /> 使用内置控制台实现。
    /// </summary>
    public void Register(Func<ILoggerOptions, ILoggerProvider> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);

        lock (_gate)
        {
            if (_registered is not null)
                throw new InvalidOperationException("Logger.Register called more than once");
            if (_everConfigured || _configuring)
                throw new InvalidOperationException("Logger.Register must be called before Logger.Config");

            _registered = factory;
        }
    }

    /// <summary>
    ///     按配置切换到正式日志管道；配置不合法（如默认级别写成 none、模板为空或缺少 {Message}）
    ///     或底层输出初始化失败时直接抛错，原有管道保持不变，可以改完再 Config。
    /// </summary>
    public void Config(ILoggerOptions options)
    {
        LogPipeline next, old;
        lock (_gate)
        {
            if (_configured || _configuring)
                throw new InvalidOperationException("Logger.Config called more than once");

            // 新管道建好之前不碰现有管道：建失败直接抛出；_configuring 拦住外部工厂委托在同线程里重入 Config/Register
            _configuring = true;
            try
            {
                next = new LogPipeline(options, _registered);
            }
            finally
            {
                _configuring = false;
            }

            old = Interlocked.Exchange(ref _pipeline, next);
            _configured = true;
            _everConfigured = true;
        }

        old.Dispose();
    }

    /// <summary>关闭当前输出管道并退回出厂默认控制台管道；已登记的输出实现工厂保留。</summary>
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
