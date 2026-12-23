using Aix.Logging;
using Aix.Logging.Options;
using Microsoft.Extensions.Logging;
using LoggerFactory = Aix.Logging.LoggerFactory;
using Serilog.Debugging;
using Serilog.Extensions.Logging;
using FileOptions = Aix.Logging.Options.FileOptions;

namespace Aix.Serilog;

/// <summary>
///     基于 Serilog 的日志输出实现：支持控制台与按天/按大小滚动文件输出，
///     每一路输出背后都是一条先进先出的队列加一个专用写入线程，队列满时等待、不丢日志；
///     文件写不进去时在标准错误输出报告，恢复后先补写一条丢失说明再继续写。
///     按日志配置构造好，作为参数传给 <see cref="LoggerFactory.Config" />（Aix.Hosting 启动时做这一步），之后归 LoggerFactory 所有：
///     随 <see cref="LoggerFactory.Dispose" /> 释放；LoggerFactory.Config 没接住（抛错）时当场释放。
/// </summary>
public sealed class SerilogProvider : ILoggerProvider
{
    private readonly SerilogLoggerProvider _provider;

    public SerilogProvider(ILoggerOptions options)
        : this(options, SerilogPipeline.QueueCapacity)
    {
    }

    // 队列容量单独成一个构造函数：只有测试要把它调小（背压用例得先把队列写满），外面接日志按配置建就行
    internal SerilogProvider(ILoggerOptions options, int queueCapacity)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Serilog 自己遇到问题时默认一声不吭（如释放后还有日志写进来、日志对象格式化出错），接到标准错误输出才看得见
        SelfLog.Enable(Console.Error);

        var file = string.IsNullOrEmpty(options.File.Path) ? null : OpenFile(options.File, options.Template);
        try
        {
            _provider = new SerilogLoggerProvider(SerilogPipeline.CreateLogger(options, file, queueCapacity), true);
        }
        catch
        {
            file?.Dispose();
            throw;
        }
    }

    public ILogger CreateLogger(string categoryName)
    {
        return _provider.CreateLogger(categoryName);
    }

    /// <summary>把队列里剩下的日志全部写完，再关闭控制台和文件输出。</summary>
    public void Dispose()
    {
        _provider.Dispose();
    }

    private static FileWriter OpenFile(FileOptions options, string outputTemplate)
    {
        var writer = new FileWriter(
            options.Path, () => SerilogPipeline.CreateFileSink(options, outputTemplate), TimeProvider.System,
            Console.Error);
        try
        {
            writer.Start();
            return writer;
        }
        catch
        {
            writer.Dispose();
            throw;
        }
    }
}
