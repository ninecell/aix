namespace Aix.Logging.Options;

/// <summary>
/// 设置日志文件的路径、大小上限和保留天数。
/// 说明：使用 Serilog 输出时，每天更换文件，达到大小上限时在当天的文件名后追加序号。
/// 例如 logs/game-.log 会生成 logs/game-20261013.log、logs/game-20261013_001.log 等文件。
/// 进程重启后继续向当天最新的文件追加日志。
/// </summary>
public sealed record FileOptions
{
    /// <summary>日志文件路径，留空表示不写文件。
    /// 说明：相对路径从进程的当前目录算起，目录不存在时会自动创建。</summary>
    public string Path { get; init; } = "";

    /// <summary>触发更换日志文件的大小，单位为兆字节（1,048,576 字节）。
    /// 注意：设置时至少为 1，未设置时只按天更换文件。Serilog 不会拆分单条日志，因此文件可能超过设定大小。</summary>
    public int? MaxSizeMB { get; init; }

    /// <summary>
    /// 日志文件的保留天数，不设置则不删除旧文件。
    /// 注意：设置时至少为 1。启动或切换文件时，按文件名中的日期清理过期日志。
    /// </summary>
    public int? RetainDays { get; init; }
}
