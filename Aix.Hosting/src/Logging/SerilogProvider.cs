using System.Runtime.CompilerServices;
using Aix.Logging;
using Aix.Logging.Options;
using FileOptions = Aix.Logging.Options.FileOptions;
using Microsoft.Extensions.Logging;
using Serilog.Debugging;
using Serilog.Extensions.Logging;

namespace Aix.Hosting.Logging;

/// <summary>
/// 基于 Serilog 的日志输出实现：支持控制台与按天/按大小滚动文件输出，
/// 每一路输出背后都是一条先进先出的队列加一个专用写入线程，队列满时等待、不丢日志；
/// 文件写不进去时在标准错误输出报告，恢复后先补写一条丢失说明再继续写。
/// 首次访问 Aix.Hosting 内类型时由模块初始化器自动向 <see cref="Logger.Register"/> 登记，无需手动接线。
/// </summary>
internal sealed class SerilogProvider : ILoggerProvider
{
    private readonly SerilogLoggerProvider _provider;

    /// <summary>按配置建好控制台和文件输出；配置了文件时会当场写入第一行，写不进去直接抛出异常。</summary>
    public SerilogProvider(ILoggerOptions options)
        : this(options, SerilogPipeline.QueueCapacity)
    {
    }

    internal SerilogProvider(ILoggerOptions options, int queueCapacity)
    {
        ArgumentNullException.ThrowIfNull(options);

        // Serilog 自己遇到问题时默认一声不吭（如释放后还有日志写进来、日志对象格式化出错），接到标准错误输出才看得见
        SelfLog.Enable(Console.Error);

        var file = string.IsNullOrEmpty(options.File.Path) ? null : OpenFile(options.File, options.Template);
        try
        {
            _provider = new SerilogLoggerProvider(SerilogPipeline.CreateLogger(options, file, queueCapacity), dispose: true);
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

internal static class LoggingRegistration
{
    // Aix.Hosting 是服务端程序集，按设计在首次访问程序集内任意类型时自动向 Aix.Logging 登记 Serilog 实现。
    // 注意 .NET 模块初始化器的时机：不是装入内存时跑，而是首次触碰 Aix.Hosting 里的类型时才跑；
    // 引用了 Aix.Hosting 的进程不要在这之前调用 Logger.Config 或 Logger.Register，否则此处登记会因顺序冲突失败。
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        Logger.Register(static options => new SerilogProvider(options));
    }
}
