using Aix.Logging;
using Aix.Logging.Options;
using Microsoft.Extensions.Logging;
using LoggerFactory = Aix.Logging.LoggerFactory;
using Serilog.Debugging;
using Serilog.Extensions.Logging;
using FileOptions = Aix.Logging.Options.FileOptions;

namespace Aix.Serilog;

/// <summary>
///     通过 Serilog 将日志异步写到控制台或文件，也可以同时写到两处。
///     说明：控制台和文件分别按入队顺序写入，队列满时写日志的调用会等待。文件写入失败时向标准错误输出报告，恢复后补写丢失说明。
///     注意：传给 <see cref="LoggerFactory.Config" /> 后由工厂负责释放。配置失败时立即释放，成功后随 <see cref="LoggerFactory.Dispose" /> 释放。
/// </summary>
public sealed class SerilogProvider : ILoggerProvider
{
    // 负责为各日志类别创建 Serilog 记录器的输出实现。
    private readonly SerilogLoggerProvider _provider;

    // 按配置初始化日志输出。
    // 注意：启用文件输出时，构造函数会同步写入启动记录。无法写入时构造失败，不会等到第一条业务日志才报错。
    public SerilogProvider(ILoggerOptions options)
        : this(options, SerilogPipeline.QueueCapacity)
    {
    }

    // 按指定的队列容量初始化各路日志输出。
    internal SerilogProvider(ILoggerOptions options, int queueCapacity)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Serilog 默认不显示内部错误，重定向到标准错误输出才能发现格式化等问题。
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

    // 为指定类别创建日志记录器，将日志交给已启用的 Serilog 输出队列。
    // 注意：直接使用此记录器不会应用 LoggerFactory 的类别级别设置，也不参与消息模板统计。
    public ILogger CreateLogger(string categoryName)
    {
        return _provider.CreateLogger(categoryName);
    }

    /// <summary>等待队列中的日志处理完毕，再释放已启用的输出。</summary>
    public void Dispose()
    {
        _provider.Dispose();
    }

    // 创建文件写入器，在启动异步输出前写入启动记录，确认日志文件可写。
    // 注意：初始化失败时释放写入器并抛出异常。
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
