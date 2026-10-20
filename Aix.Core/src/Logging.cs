using Aix.Logging;
using Microsoft.Extensions.Logging;

namespace Aix.Core;

public static class Logging
{
    private static LogFactory? _factory;

    public static void Config(LoggingOptions options)
    {
        _factory ??= new LogFactory(options);
    }

    public static ILogger Create(string key)
    {
        return _factory == null
            ? throw new Exception($"Logger factory not initialized")
            : _factory.CreateLogger(key);
    }

    public static void Dispose()
    {
        _factory?.Dispose();
    }
}
