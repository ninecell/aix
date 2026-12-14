using Aix.Logging.Options;
using Microsoft.Extensions.Logging;

namespace Aix.Logging;

/// <summary>
///     进程级的日志把手：出厂自带默认控制台输出（Info 及以上），没调 <see cref="Config" /> 也能
///     <see cref="Create" /> 和写日志；启动流程读完配置后调一次 <see cref="Config" /> 切换到正式管道，
///     之前已经拿到并存成字段的 <see cref="ILogger" /> 会自动跟着切过去，不用重新获取。
///     外部输出实现（如 Aix.Hosting 的 Serilog）在 <see cref="Config" /> 之前通过 <see cref="Register" /> 登记一次；
///     没登记时 <see cref="Config" /> 使用内置控制台实现。
///     退出时调 <see cref="Dispose" /> 冲完未写出的日志并关闭输出，门面退回默认控制台状态（已登记的实现保留）。
///     不叫 Logging 或 Log：前者会被命名空间 Aix.Logging 自己的名字挡住（调用方解析不到），
///     后者与 Proto.Log 在同时 using Proto 的文件里撞名。
/// </summary>
public static class Logger
{
    /// <summary>配置文件里日志配置的段名，即 [logging]。</summary>
    public const string ConfigName = "logging";

    /// <summary>
    ///     默认行格式：没配 template 时的输出模板。Logger.Config 之前的出厂默认控制台输出也用它，
    ///     所以配置前后的日志行格式连续。
    /// </summary>
    public const string DefaultTemplate =
        "{Timestamp:HH:mm:ss.fff} [{Level:u3}] {SourceContext}: {Message:l}{NewLine}{Exception}";

    private static readonly LogFactory Factory = new();

    /// <summary>
    ///     登记进程级的日志输出实现工厂；必须在 <see cref="Config" /> 之前调用，全进程只允许登记一次。
    ///     没登记时 <see cref="Config" /> 使用内置控制台实现（按 template 渲染，但不写文件：配了 file.path 直接报错）。
    /// </summary>
    /// <param name="factory">按配置创建 <see cref="ILoggerProvider" /> 的工厂委托。</param>
    public static void Register(Func<ILoggerOptions, ILoggerProvider> factory)
    {
        Factory.Register(factory);
    }

    /// <summary>
    ///     按配置切换到正式日志管道；没 <see cref="Dispose" /> 之前只能调一次，再调直接抛错。
    ///     配置不合法（如默认级别写成 none、模板为空或缺少 {Message}）或底层输出初始化失败时直接抛错，
    ///     原有管道保持不变。
    /// </summary>
    /// <param name="options">日志配置；[logging] 段没写时由调用方传默认配置（Aix.Hosting 里是 LoggerSection.Default）。</param>
    public static void Config(ILoggerOptions options)
    {
        Factory.Config(options);
    }

    // create logger for type
    public static ILogger Create<T>()
    {
        return Create(typeof(T).Name);
    }

    /// <summary>
    ///     按名字拿一个 logger；同一个名字每次拿到的是同一个对象，拿一次存成字段重复用。
    ///     名字本身区分大小写（Game.Lobby 和 game.lobby 是两个 logger），只有按名字匹配级别时不分大小写。
    /// </summary>
    /// <param name="name">类别名，如 Game.Lobby；[logging.level] 和运行时调级别都按它匹配，带上实例号就能按实例调。</param>
    /// <returns>写日志用的 logger。</returns>
    public static ILogger Create(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return Factory.CreateLogger(name);
    }

    /// <summary>调全局默认级别，改完下一次日志调用就生效。不能传 None（那等于全关），传了直接抛错。</summary>
    /// <param name="level">新的默认级别。</param>
    public static void SetLevel(Level level)
    {
        Factory.SetLevel(level);
    }

    /// <summary>
    ///     给一个类别名加一条或改一条级别条目，按点号前缀作用、最长的赢——和 [logging.level] 同一套规则。
    ///     名字带实例号（如 Game.Room.room-5）就是按实例调，只影响这一个实例。
    /// </summary>
    /// <param name="name">类别名，或带实例号的全名。</param>
    /// <param name="level">该名字的级别。</param>
    public static void SetLevel(string name, Level level)
    {
        Factory.SetLevel(name, level);
    }

    /// <summary>删掉一条运行时加的条目，回落到配置文件里写的级别；配置也没配就回落默认。</summary>
    /// <param name="name">当初用 <see cref="SetLevel(string, Level)" /> 改过的名字。</param>
    public static void ClearLevel(string name)
    {
        Factory.ClearLevel(name);
    }

    /// <summary>查一个名字当前生效的级别（配置与运行时改动算完后的结果）。</summary>
    /// <param name="name">类别名，或带实例号的全名。</param>
    public static Level GetLevel(string name)
    {
        return Factory.GetLevel(name);
    }

    /// <summary>
    ///     各消息模板从当前管道启用以来写了多少条日志，多的排前面——按量优化日志（删哪条、调哪个级别）看它。
    ///     凡是走这条日志管道、按模板写的都计数（短名方法、直写 Log 的模板重载）；级别没开被拦下的不计。
    /// </summary>
    public static IReadOnlyList<(string Template, long Count)> TemplateStats()
    {
        return Factory.TemplateStats();
    }

    /// <summary>
    ///     关闭当前输出管道并退回默认控制台状态，进程退出前最后调用。
    ///     已通过 <see cref="Register" /> 登记的实现保留，后续再次 <see cref="Config" /> 仍使用它。
    /// </summary>
    public static void Dispose()
    {
        Factory.Dispose();
    }
}
