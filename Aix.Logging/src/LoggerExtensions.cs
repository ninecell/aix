using Microsoft.Extensions.Logging;

namespace Aix.Logging;

/// <summary>
/// 给 <see cref="ILogger"/> 加上常见短名写日志方法，全仓库统一用这套短名。
/// 短名与级别的对应：Trace、Debug、Info（= Information）、Warn（= Warning）、Error、Fatal（= Critical）。
/// 语义与内置的 LogTrace/LogDebug/LogInformation/LogWarning/LogError/LogCritical 一致：
/// message 是消息模板（如 "actor {Id} started"），args 填充占位符；级别没开时直接返回，不产生日志对象。
/// </summary>
public static class LoggerExtensions
{
    extension(ILogger logger)
    {
        /// <summary>Trace 级别。</summary>
        public void Trace(string? message)
        {
            if (logger.IsEnabled(LogLevel.Trace))
            {
                logger.Log(LogLevel.Trace, message, args: []);
            }
        }

        /// <summary>Trace 级别，message 为消息模板，args 填充占位符。</summary>
        public void Trace(string? message, params object?[] args)
        {
            if (logger.IsEnabled(LogLevel.Trace))
            {
                logger.Log(LogLevel.Trace, message, args);
            }
        }

        /// <summary>Trace 级别，附带异常。</summary>
        public void Trace(Exception? exception, string? message)
        {
            if (logger.IsEnabled(LogLevel.Trace))
            {
                logger.Log(LogLevel.Trace, exception, message, args: []);
            }
        }

        /// <summary>Trace 级别，附带异常，message 为消息模板。</summary>
        public void Trace(Exception? exception, string? message, params object?[] args)
        {
            if (logger.IsEnabled(LogLevel.Trace))
            {
                logger.Log(LogLevel.Trace, exception, message, args);
            }
        }

        /// <summary>Debug 级别。</summary>
        public void Debug(string? message)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.Log(LogLevel.Debug, message, args: []);
            }
        }

        /// <summary>Debug 级别，message 为消息模板，args 填充占位符。</summary>
        public void Debug(string? message, params object?[] args)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.Log(LogLevel.Debug, message, args);
            }
        }

        /// <summary>Debug 级别，附带异常。</summary>
        public void Debug(Exception? exception, string? message)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.Log(LogLevel.Debug, exception, message, args: []);
            }
        }

        /// <summary>Debug 级别，附带异常，message 为消息模板。</summary>
        public void Debug(Exception? exception, string? message, params object?[] args)
        {
            if (logger.IsEnabled(LogLevel.Debug))
            {
                logger.Log(LogLevel.Debug, exception, message, args);
            }
        }

        /// <summary>Info 级别（= Information）。</summary>
        public void Info(string? message)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.Log(LogLevel.Information, message, args: []);
            }
        }

        /// <summary>Info 级别（= Information），message 为消息模板，args 填充占位符。</summary>
        public void Info(string? message, params object?[] args)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.Log(LogLevel.Information, message, args);
            }
        }

        /// <summary>Info 级别（= Information），附带异常。</summary>
        public void Info(Exception? exception, string? message)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.Log(LogLevel.Information, exception, message, args: []);
            }
        }

        /// <summary>Info 级别（= Information），附带异常，message 为消息模板。</summary>
        public void Info(Exception? exception, string? message, params object?[] args)
        {
            if (logger.IsEnabled(LogLevel.Information))
            {
                logger.Log(LogLevel.Information, exception, message, args);
            }
        }

        /// <summary>Warn 级别（= Warning）。</summary>
        public void Warn(string? message)
        {
            if (logger.IsEnabled(LogLevel.Warning))
            {
                logger.Log(LogLevel.Warning, message, args: []);
            }
        }

        /// <summary>Warn 级别（= Warning），message 为消息模板，args 填充占位符。</summary>
        public void Warn(string? message, params object?[] args)
        {
            if (logger.IsEnabled(LogLevel.Warning))
            {
                logger.Log(LogLevel.Warning, message, args);
            }
        }

        /// <summary>Warn 级别（= Warning），附带异常。</summary>
        public void Warn(Exception? exception, string? message)
        {
            if (logger.IsEnabled(LogLevel.Warning))
            {
                logger.Log(LogLevel.Warning, exception, message, args: []);
            }
        }

        /// <summary>Warn 级别（= Warning），附带异常，message 为消息模板。</summary>
        public void Warn(Exception? exception, string? message, params object?[] args)
        {
            if (logger.IsEnabled(LogLevel.Warning))
            {
                logger.Log(LogLevel.Warning, exception, message, args);
            }
        }

        /// <summary>Error 级别。</summary>
        public void Error(string? message)
        {
            if (logger.IsEnabled(LogLevel.Error))
            {
                logger.Log(LogLevel.Error, message, args: []);
            }
        }

        /// <summary>Error 级别，message 为消息模板，args 填充占位符。</summary>
        public void Error(string? message, params object?[] args)
        {
            if (logger.IsEnabled(LogLevel.Error))
            {
                logger.Log(LogLevel.Error, message, args);
            }
        }

        /// <summary>Error 级别，附带异常。</summary>
        public void Error(Exception? exception, string? message)
        {
            if (logger.IsEnabled(LogLevel.Error))
            {
                logger.Log(LogLevel.Error, exception, message, args: []);
            }
        }

        /// <summary>Error 级别，附带异常，message 为消息模板。</summary>
        public void Error(Exception? exception, string? message, params object?[] args)
        {
            if (logger.IsEnabled(LogLevel.Error))
            {
                logger.Log(LogLevel.Error, exception, message, args);
            }
        }

        /// <summary>Fatal 级别（= Critical）。</summary>
        public void Fatal(string? message)
        {
            if (logger.IsEnabled(LogLevel.Critical))
            {
                logger.Log(LogLevel.Critical, message, args: []);
            }
        }

        /// <summary>Fatal 级别（= Critical），message 为消息模板，args 填充占位符。</summary>
        public void Fatal(string? message, params object?[] args)
        {
            if (logger.IsEnabled(LogLevel.Critical))
            {
                logger.Log(LogLevel.Critical, message, args);
            }
        }

        /// <summary>Fatal 级别（= Critical），附带异常。</summary>
        public void Fatal(Exception? exception, string? message)
        {
            if (logger.IsEnabled(LogLevel.Critical))
            {
                logger.Log(LogLevel.Critical, exception, message, args: []);
            }
        }

        /// <summary>Fatal 级别（= Critical），附带异常，message 为消息模板。</summary>
        public void Fatal(Exception? exception, string? message, params object?[] args)
        {
            if (logger.IsEnabled(LogLevel.Critical))
            {
                logger.Log(LogLevel.Critical, exception, message, args);
            }
        }
    }
}
