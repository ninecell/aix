using Aix.Logging.Options;
using FileOptions = Aix.Logging.Options.FileOptions;
using Microsoft.Extensions.Logging;

namespace Aix.Logging;

// 一次配置生效的完整输出管道：包含校验过的级别表、模板登记簿与底层 ILoggerProvider。
// 每次 Logger.Config 或 Logger.Dispose 都会建一条新管道替换旧管道，GatedLogger 比对管道引用即可自动切换。
internal sealed class LogPipeline : IDisposable
{
    private readonly ILoggerProvider _provider;

    public LevelTable Levels { get; }

    public TemplateRegistry Templates { get; }

    // factory 是 Logger.Register 登记的输出实现工厂；没登记时用内置控制台实现
    public LogPipeline(ILoggerOptions options, Func<ILoggerOptions, ILoggerProvider>? factory = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var parsedTemplate = Validate(options);

        // [logging.level] 是纯字典："default" 是保留键当全局默认，其余每个键都是类别名，均不分大小写
        var defaultLevel = Level.Info;
        var categories = new Dictionary<string, Level>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, level) in options.Level)
            if (name.Equals("default", StringComparison.OrdinalIgnoreCase)) defaultLevel = level;
            else categories[name] = level;

        Levels = new LevelTable(defaultLevel, categories);
        Templates = new TemplateRegistry(parsedTemplate.HasMessageTemplate);
        _provider = (factory ?? CreateConsole)(options)
                    ?? throw new InvalidOperationException("Registered logger provider factory returned null.");
    }

    public static LogPipeline CreateDefault()
    {
        return new LogPipeline(ConsoleDefaultOptions.Instance);
    }

    public ILogger CreateInner(string categoryName)
    {
        return _provider.CreateLogger(categoryName);
    }

    public void Dispose()
    {
        _provider.Dispose();
    }

    private static ILoggerProvider CreateConsole(ILoggerOptions options)
    {
        return new ConsoleLoggerProvider(options);
    }

    private static OutputTemplate Validate(ILoggerOptions options)
    {
        if (options.Level is null)
            throw new ArgumentException("Log level table must not be null.", nameof(options));
        if (options.File is null)
            throw new ArgumentException("Log file options must not be null.", nameof(options));
        if (options.File.MaxSizeMB is int maxSize && maxSize < 1)
            throw new ArgumentException(
                $"Log file size limit must be at least 1 MB when set, but was {maxSize}", nameof(options));
        if (options.File.RetainDays < 1)
            throw new ArgumentException(
                $"Log file retention must be at least 1 day, but was {options.File.RetainDays}", nameof(options));

        // 模板里没有消息字段会把日志内容静默弄丢，启动时就拦下；用模板解析器判断，避免双大括号转义或写坏的占位符绕过校验。
        // 留空或全是空白也拦：配置里不写 template 走上层默认，写了就必须是合法模板
        if (string.IsNullOrWhiteSpace(options.Template))
            throw new ArgumentException(
                "Output template must not be blank; remove the template line from the config to use the default format",
                nameof(options));

        var parsed = OutputTemplate.Parse(options.Template);
        if (!parsed.HasMessage)
            throw new ArgumentException(
                $"Output template must contain {{Message}} (case-sensitive), but was: {options.Template}",
                nameof(options));
        return parsed;
    }

    // 出厂默认控制台管道自用的配置：只输出控制台、Info 及以上、用 Logger.DefaultTemplate 当行格式，
    // 保证调用 Logger.Config 之前和之后的日志行格式连续
    private sealed class ConsoleDefaultOptions : ILoggerOptions
    {
        public static readonly ConsoleDefaultOptions Instance = new();

        public Dictionary<string, Level> Level { get; } = [];

        public bool Console => true;

        public string Template => Logger.DefaultTemplate;

        public FileOptions File { get; } = new();
    }
}
