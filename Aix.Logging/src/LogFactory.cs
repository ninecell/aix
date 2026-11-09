using System.Collections.Concurrent;
using Aix.Logging.Options;
using FileOptions = Aix.Logging.Options.FileOptions;
using Microsoft.Extensions.Logging;
using Serilog.Debugging;
using Serilog.Extensions.Logging;

namespace Aix.Logging;

/// <summary>
/// 按 <see cref="ILoggerOptions"/> 建好控制台和文件输出的日志工厂，各组件和业务代码都从它拿 <see cref="ILogger"/> 写日志。
/// 级别判断也归它管：[logging.level] 的配置是初始级别表，运行中可用 <see cref="SetLevel(string, Level)"/> 调
/// （含带实例号的名字，即按实例调），改完下一次日志调用立即生效，不用重建 logger。
/// 每一路输出（控制台、文件）背后都是一条先进先出的队列加一个专用写入线程：写日志的调用只把日志放进队列，
/// 由写入线程按进队列的先后写出去。所以再多线程同时写同一个文件也不会写乱；同一个线程（或同一个 actor）
/// 写的日志、以及有先后因果的日志（A 写完再通知 B，B 再写），在文件里都保持先后顺序。
/// 队列满了，写日志的调用会一直等到有空位——宁可等，也不丢日志。唯一会丢日志的情况是文件写不进去（如磁盘满），
/// 这时会在标准错误输出上报告，并在恢复写入后先往文件里补一条说明，写明丢了多少条、丢在哪段时间。
/// 一个进程只建一个，最先创建、最后释放；释放时会把队列里剩下的日志全部写完再关闭文件，
/// 释放之后再写的日志会丢失（Serilog 会在标准错误输出上报告）。
/// </summary>
// 进程外的代码不直接碰它：建工厂、拿 logger、调级别都走 Logger 门面
internal sealed class LogFactory : ILoggerFactory
{
    private readonly SerilogLoggerFactory _factory;
    private readonly LevelTable _levels;
    private readonly TemplateRegistry _templates;
    private readonly ConcurrentDictionary<string, ILogger> _loggers = new(StringComparer.Ordinal);

    /// <summary>按配置建好日志输出。配置了文件时会当场写入第一行，写不进去直接抛出异常。</summary>
    /// <param name="options">日志配置。</param>
    /// <exception cref="ArgumentException">配置值不合法，如文件大小上限小于 1 MB。</exception>
    /// <exception cref="IOException">配置了文件但写不进去：目录建不了、没有写权限、磁盘满等。</exception>
    public LogFactory(ILoggerOptions options)
        : this(options, SerilogPipeline.QueueCapacity)
    {
    }

    internal LogFactory(ILoggerOptions options, int queueCapacity)
    {
        ArgumentNullException.ThrowIfNull(options);
        Validate(options);

        // [logging.level] 是纯字典："default" 是保留键当全局默认，其余每个键都是类别名。
        // 保留键和类别名都不分大小写——树路径键全程不分大小写，照着树里其他键的读法来
        var defaultLevel = Level.Info;
        var categories = new Dictionary<string, Level>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, level) in options.Level)
            if (name.Equals("default", StringComparison.OrdinalIgnoreCase)) defaultLevel = level;
            else categories[name] = level;
        _levels = new LevelTable(defaultLevel, categories);
        _templates = new TemplateRegistry(options.Template);

        // Serilog 自己遇到问题时默认一声不吭（如释放后还有日志写进来、日志对象格式化出错），接到标准错误输出才看得见
        SelfLog.Enable(Console.Error);

        var file = options.File.Path.Length == 0 ? null : OpenFile(options.File, options.Template);
        try
        {
            _factory = new SerilogLoggerFactory(SerilogPipeline.CreateLogger(options, file, queueCapacity), true);
        }
        catch
        {
            file?.Dispose();
            throw;
        }
    }

    /// <summary>取一个按类别写日志的 <see cref="ILogger"/>；同一类别每次拿到的是同一个对象。</summary>
    /// <param name="categoryName">类别名，通常是写日志那个类型的全名；按它匹配单独指定的级别。</param>
    /// <returns>写日志用的 <see cref="ILogger"/>。</returns>
    public ILogger CreateLogger(string categoryName)
    {
        return _loggers.GetOrAdd(
            categoryName,
            static (name, self) => new GatedLogger(name, self._factory.CreateLogger(name), self._levels, self._templates),
            this);
    }

    // 各消息模板从启动以来的日志条数（多的在前）；按量优化日志（删哪条、调哪个级别）看它
    internal IReadOnlyList<(string Template, long Count)> TemplateStats()
    {
        return _templates.Snapshot();
    }

    /// <summary>调全局默认级别，改完下一次日志调用就生效。</summary>
    /// <param name="level">新的默认级别。</param>
    /// <exception cref="ArgumentException">level 为 None：默认级别不能是 None，那等于全关。</exception>
    public void SetLevel(Level level)
    {
        _levels.SetDefaultLevel(level);
    }

    /// <summary>
    /// 给一个类别名加一条或改一条级别条目，按点号前缀作用、最长的赢——和 [logging.level] 同一套规则。
    /// 名字带实例号（如 Game.Room.room-5）就是按实例调，只影响这一个实例。
    /// </summary>
    /// <param name="name">类别名，或带实例号的全名。</param>
    /// <param name="level">该名字的级别。</param>
    /// <exception cref="ArgumentException">name 为 null 或空白。</exception>
    public void SetLevel(string name, Level level)
    {
        RequireName(name);
        _levels.SetLevel(name, level);
    }

    /// <summary>删掉一条运行时加的条目，回落到配置文件里写的级别；配置也没配就回落默认。</summary>
    /// <param name="name">当初用 <see cref="SetLevel(string, Level)"/> 改过的名字。</param>
    /// <exception cref="ArgumentException">name 为 null 或空白。</exception>
    public void ClearLevel(string name)
    {
        RequireName(name);
        _levels.ClearLevel(name);
    }

    /// <summary>查一个名字当前生效的级别（配置与运行时改动算完后的结果）。</summary>
    /// <param name="name">类别名，或带实例号的全名。</param>
    /// <exception cref="ArgumentException">name 为 null 或空白。</exception>
    public Level GetLevel(string name)
    {
        RequireName(name);
        return _levels.EffectiveLevel(name);
    }

    /// <summary>不支持：日志写到哪里只由 <see cref="ILoggerOptions"/> 决定，不能在运行中追加输出。</summary>
    /// <param name="provider">要追加的输出。</param>
    /// <exception cref="NotSupportedException">总是抛出。</exception>
    public void AddProvider(ILoggerProvider provider)
    {
        throw new NotSupportedException(
            "Log outputs are defined by the logging options; adding logger providers is not supported.");
    }

    /// <summary>把队列里剩下的日志全部写完，再关闭控制台和文件输出。</summary>
    public void Dispose()
    {
        _factory.Dispose();
    }

    private static void Validate(ILoggerOptions options)
    {
        if (options.File.MaxSizeMB is int maxSize && maxSize < 1)
            throw new ArgumentException(
                $"Log file size limit must be at least 1 MB when set, but was {maxSize}", nameof(options));
        if (options.File.RetainDays < 1)
            throw new ArgumentException(
                $"Log file retention must be at least 1 day, but was {options.File.RetainDays}", nameof(options));

        // 模板里没有消息字段会把日志内容静默弄丢，启动时就拦下；{Message:l} 这样带格式的也算。
        // 留空或全是空白也拦：默认值归宿主侧的实现管，这里不替它兜底——要默认格式就把 template 这行从配置里删掉
        if (string.IsNullOrWhiteSpace(options.Template))
            throw new ArgumentException(
                "Output template must not be blank; remove the template line from the config to use the default format",
                nameof(options));
        if (!options.Template.Contains("{Message}") && !options.Template.Contains("{Message:"))
            throw new ArgumentException(
                $"Output template must contain {{Message}} (case-sensitive), but was: {options.Template}",
                nameof(options));
    }

    private static void RequireName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Level name must not be null or whitespace.", nameof(name));
    }

    private static FileWriter OpenFile(FileOptions options, string outputTemplate)
    {
        var writer = new FileWriter(
            options.Path, () => SerilogPipeline.CreateFileSink(options, outputTemplate), TimeProvider.System,
            Console.Error);
        writer.Start();
        return writer;
    }
}
