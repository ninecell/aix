using System.Text;
using Aix.Conf;
using Aix.Hosting.Configs;
using Aix.Logging;
using Aix.Serilog;
using Xunit;

namespace Aix.Hosting.Tests;

// [logging] 段：日志配置的默认值只有 LoggerSection 这一份（Aix.Logging 只消费不持有默认值），
// 这里锁默认值的字面、证明生成的样本装得回去、默认行格式真的照默认模板渲染
public sealed class LoggerSectionTests
{
    [Fact]
    public void Default_全默认_只输出控制台_Info及以上_不写文件()
    {
        var options = LoggerSection.Default;

        Assert.Equal("logging", options.SectionName);
        Assert.True(options.Console);
        Assert.Empty(options.Level); // 没写 default 键 = 默认级别 Info，由 LogPipeline 兜底
        Assert.Equal("{Timestamp:yyyy.MMdd.HHmm.ssfff} [{Level:u3}] {SourceContext}: {Message:l}{NewLine}{Exception}",
            options.Template);
        Assert.Equal("", options.File.Path);
    }

    [Fact]
    public void 样本_生成的toml装回配置树_绑定结果与默认一致()
    {
        // 生成的样本里 [logging.level] 是个空表头：装回去要能绑定成空字典（样本必须装得回去才算数）。
        // 不能整个 Assert.Equal:record 相等按字段比,Level/Extra 字段是字典(不重写 Equals,引用不同即不等)
        var toml = LoggerSection.Default.Sample();

        // 字典属性的 Item 也要出注释：Level 默认空字典，没有这行 [logging.level] 就只剩个空表头
        Assert.Contains("# level table", toml);
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(toml));
        var space = Config.Load(stream);
        var bound = space.Get<LoggerSection>();

        Assert.True(bound.Console);
        Assert.Empty(bound.Level);
        Assert.Equal(LoggerSection.Default.Template, bound.Template);
        Assert.Equal(LoggerSection.Default.File, bound.File);
        Assert.Empty(bound.Extra);
    }

    [Fact]
    public void 默认行格式_经门面真的按默认模板渲染()
    {
        // BooterTests 直构 Booter 不走 Server 的收尾,LoggerFactory 可能还挂着配置;门面 Dispose 可重来,先退干净
        LoggerFactory.Dispose();

        // 换掉标准输出把控制台那路接住;写入线程在门面释放前会把队列写完,都发生在换回标准输出之前
        var output = new StringWriter();
        var original = Console.Out;
        Console.SetOut(output);
        try
        {
            // 与 Server.Prepare 同一步: 按默认配置建 Serilog 输出实例, 交给 LoggerFactory.Config
            var options = LoggerSection.Default;
            LoggerFactory.Config(options, new SerilogProvider(options));
            LoggerFactory.Create("Game.Lobby").Info("hello default");
            LoggerFactory.Dispose();
        }
        finally
        {
            Console.SetOut(original);
        }

        Assert.Matches(
            @"^\d{4}\.\d{4}\.\d{4}\.\d{5} \[INF\] Game\.Lobby: hello default\r?\n$",
            output.ToString());
    }
}
