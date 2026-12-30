using Microsoft.Extensions.Logging;

namespace Aix.Logging;

/// <summary>
///     为 <see cref="ILogger" /> 提供记录调试信息、常规信息、警告和错误的简短方法。
///     说明：参数按位置填入占位符，多余的参数会被忽略。记录异常时把异常放在模板前面。
///     注意：参数不足可能导致整条日志无法输出。单独传入 null 等同于不传参数；要给一个占位符传空值，请写 <c>(object?)null</c>。
///     说明：<see cref="LoggerFactory.TemplateStats" /> 按模板原文计数，变化的值应作为参数传入。
/// </summary>
public static class LoggerExtensions
{
    extension(ILogger logger)
    {
        /// <summary>记录调试信息。</summary>
        public void Debug(string template, params object?[] args)
        {
            Write(logger, LogLevel.Debug, null, template, args);
        }

        /// <summary>记录调试信息和相关异常。</summary>
        public void Debug(Exception? exception, string template, params object?[] args)
        {
            Write(logger, LogLevel.Debug, exception, template, args);
        }

        /// <summary>记录常规运行信息。</summary>
        public void Info(string template, params object?[] args)
        {
            Write(logger, LogLevel.Information, null, template, args);
        }

        /// <summary>记录常规运行信息和相关异常。</summary>
        public void Info(Exception? exception, string template, params object?[] args)
        {
            Write(logger, LogLevel.Information, exception, template, args);
        }

        /// <summary>记录警告。</summary>
        public void Warn(string template, params object?[] args)
        {
            Write(logger, LogLevel.Warning, null, template, args);
        }

        /// <summary>记录警告和相关异常。</summary>
        public void Warn(Exception? exception, string template, params object?[] args)
        {
            Write(logger, LogLevel.Warning, exception, template, args);
        }

        /// <summary>记录错误。</summary>
        public void Error(string template, params object?[] args)
        {
            Write(logger, LogLevel.Error, null, template, args);
        }

        /// <summary>记录错误和相关异常。</summary>
        public void Error(Exception? exception, string template, params object?[] args)
        {
            Write(logger, LogLevel.Error, exception, template, args);
        }
    }

    // 只在指定级别启用时写日志，避免为被过滤的消息创建日志对象。
    private static void Write(ILogger logger, LogLevel level, Exception? exception, string template, object?[] args)
    {
        if (!logger.IsEnabled(level)) return;
        logger.Log(level, exception, template, args);
    }
}
