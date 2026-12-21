using Microsoft.Extensions.Logging;

namespace Aix.Logging;

/// <summary>
///     给 <see cref="ILogger" /> 加上常见短名写日志方法，全仓库统一用这套短名。
///     短名与级别的对应：Debug、Info（= Information）、Warn（= Warning）、Error。
///     语义与内置的 LogDebug/LogInformation/LogWarning/LogError 一致：
///     template 是消息模板（如 "actor {Id} started"），参数按位置填占位符，个数不限；
///     占位符要写就得写全，比模板里占位符多的参数会被丢弃；级别没开时直接返回，不产生日志对象。
///     传单个 null 会被 C# 当成整个参数数组（等于没传参数，编译器会警告提醒），
///     真要传 null 值就让它跟别的参数搭着传。
///     附带异常的重载把异常放第一个参数（和 Serilog 一致）：Warn(exception, "retry {Times}", 2)。
///     模板串就是这条日志的身份，LoggerFactory.TemplateStats() 按它统计各模板的条数——
///     所以别把整句消息用 $"..." 拼好再传（每条都成了独一份的"模板"，统计就废了），
///     变化的部分写占位符、值走参数。
///     模板里写了占位符却没传够参数，这一行会被管道整行丢掉——日志里查不到某行，先查是不是漏传了参数。
/// </summary>
public static class LoggerExtensions
{
    extension(ILogger logger)
    {
        /// <summary>Debug 级别。</summary>
        public void Debug(string template, params object?[] args)
        {
            Write(logger, LogLevel.Debug, null, template, args);
        }

        /// <summary>Debug 级别，附带异常。</summary>
        public void Debug(Exception? exception, string template, params object?[] args)
        {
            Write(logger, LogLevel.Debug, exception, template, args);
        }

        /// <summary>Info 级别（= Information）。</summary>
        public void Info(string template, params object?[] args)
        {
            Write(logger, LogLevel.Information, null, template, args);
        }

        /// <summary>Info 级别（= Information），附带异常。</summary>
        public void Info(Exception? exception, string template, params object?[] args)
        {
            Write(logger, LogLevel.Information, exception, template, args);
        }

        /// <summary>Warn 级别（= Warning）。</summary>
        public void Warn(string template, params object?[] args)
        {
            Write(logger, LogLevel.Warning, null, template, args);
        }

        /// <summary>Warn 级别（= Warning），附带异常。</summary>
        public void Warn(Exception? exception, string template, params object?[] args)
        {
            Write(logger, LogLevel.Warning, exception, template, args);
        }

        /// <summary>Error 级别。</summary>
        public void Error(string template, params object?[] args)
        {
            Write(logger, LogLevel.Error, null, template, args);
        }

        /// <summary>Error 级别，附带异常。</summary>
        public void Error(Exception? exception, string template, params object?[] args)
        {
            Write(logger, LogLevel.Error, exception, template, args);
        }
    }

    // 全部重载汇到这一个方法：先看级别，级别没开连日志对象都不生成
    private static void Write(ILogger logger, LogLevel level, Exception? exception, string template, object?[] args)
    {
        if (!logger.IsEnabled(level)) return;
        logger.Log(level, exception, template, args);
    }
}
