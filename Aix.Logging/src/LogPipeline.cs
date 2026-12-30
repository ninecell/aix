using Aix.Logging.Options;
using FileOptions = Aix.Logging.Options.FileOptions;
using Microsoft.Extensions.Logging;

namespace Aix.Logging;

// 管理一次配置对应的日志级别、模板统计和输出。
internal sealed class LogPipeline : IDisposable
{
    // 负责实际写入日志的输出实现。
    private readonly ILoggerProvider _provider;

    // 各类别的最低日志级别和匹配规则。
    public LevelTable Levels { get; }

    // 当前管道的消息模板统计和模板属性。
    public TemplateRegistry Templates { get; }

    // 检查配置并初始化日志输出，未指定输出实现时使用内置控制台。
    // 说明：管道释放时也会释放传入的 provider。
    public LogPipeline(ILoggerOptions options, ILoggerProvider? provider = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        var parsedTemplate = Validate(options);

        // default 是保留键，不能把它当作普通类别名。
        var defaultLevel = Level.Info;
        var categories = new Dictionary<string, Level>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, level) in options.Level)
            if (name.Equals("default", StringComparison.OrdinalIgnoreCase)) defaultLevel = level;
            else categories[name] = level;

        Levels = new LevelTable(defaultLevel, categories);
        Templates = new TemplateRegistry(parsedTemplate.HasMessageTemplate);
        _provider = provider ?? new ConsoleLoggerProvider(options);
    }

    // 在首次配置前或释放自定义输出后提供默认日志管道，只向控制台写入 Info 及以上级别的日志。
    public static LogPipeline CreateDefault()
    {
        return new LogPipeline(ConsoleDefaultOptions.Instance);
    }

    // 通过当前输出实现创建记录器，负责写入已经通过级别检查的日志。
    public ILogger CreateInner(string categoryName)
    {
        return _provider.CreateLogger(categoryName);
    }

    // 释放当前管道使用的日志输出器。
    public void Dispose()
    {
        _provider.Dispose();
    }

    // 校验日志配置并返回解析后的输出模板。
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

        // 空白模板不会使用默认值，否则会掩盖配置错误。
        if (string.IsNullOrWhiteSpace(options.Template))
            throw new ArgumentException(
                "Output template must not be blank; remove the template line from the config to use the default format",
                nameof(options));

        // 只有能输出消息正文的占位符才有效，转义后的 {{Message}} 只是普通文本。
        var parsed = OutputTemplate.Parse(options.Template);
        if (!parsed.HasMessage)
            throw new ArgumentException(
                $"Output template must contain {{Message}} (case-sensitive), but was: {options.Template}",
                nameof(options));
        return parsed;
    }

    // 为首次配置前和调用 LoggerFactory.Dispose 后的日志提供默认控制台设置。
    private sealed class ConsoleDefaultOptions : ILoggerOptions
    {
        public static readonly ConsoleDefaultOptions Instance = new();

        // 默认不为任何类别单独设置级别。
        public Dictionary<string, Level> Level { get; } = [];

        // 默认向控制台写日志。
        public bool Console => true;

        // 控制台使用的默认格式。
        public string Template => LoggerFactory.DefaultTemplate;

        // 默认文件选项，不指定日志文件路径。
        public FileOptions File { get; } = new();
    }
}
