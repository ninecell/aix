namespace Aix.Core;

// 超时值, 毫秒。位置参数本身就是存储(record 自动生成 Mill 属性),
// 不要再手写字段, 否则同一个值存两份
public record Timeout(int Mill)
{
    // 不设期限: 等待方不挂计时器, 给 boot 这类合法的长时间等待用。
    // -1 沿用系统 Timeout.Infinite 的惯例
    public static readonly Timeout Infinite = new(-1);

    public static readonly Timeout OneSecond = new(1_000);
    public static readonly Timeout FiveSeconds = new(5_000);
    public static readonly Timeout OneMinute = new(60_000);
    public static readonly Timeout FiveMinutes = new(300_000);
    public static readonly Timeout OneHour = new(3_600_000);

    public static Timeout FromSeconds(int seconds)
    {
        return new Timeout(seconds * 1000);
    }
}
