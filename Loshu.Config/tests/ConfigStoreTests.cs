using Xunit;

namespace Loshu.Config.Tests;

public class ConfigStoreTests
{
    [Fact]
    public void Set与Get往返()
    {
        var store = new ConfigStore();
        store.Set(new GatewayOptions { Addr = "1.2.3.4:1" });

        Assert.Equal("1.2.3.4:1", store.Get<GatewayOptions>().Addr);
    }

    [Fact]
    public void Get未注册抛错()
        => Assert.Throws<ConfigException>(() => new ConfigStore().Get<GatewayOptions>());

    [Fact]
    public void TryGet未注册返回false()
    {
        Assert.False(new ConfigStore().TryGet<GatewayOptions>(out var options));
        Assert.Null(options);
    }

    [Fact]
    public void 非泛型Set按登记类型校验()
    {
        var store = new ConfigStore();
        store.Set(typeof(GatewayOptions), new GatewayOptions());

        Assert.Equal(1000, store.Get<GatewayOptions>().Capacity);
        Assert.Throws<ConfigException>(() => store.Set(typeof(GatewayOptions), new LoggerOptions()));
    }

    [Fact]
    public void 段名冲突抛错()
    {
        var store = new ConfigStore();
        store.Set(new GatewayOptions());

        // 显式占用 gateway 段名的另一个类型，与按约定推导的 GatewayOptions 冲突
        Assert.Throws<ConfigException>(() => store.Set(new AliasGatewayOptions()));
    }

    [Fact]
    public void Overlay覆盖字符串数字布尔()
    {
        var store = new ConfigStore();
        store.Set(new GatewayOptions());

        store.ApplyOverlay(new ConfigOverlay(new Dictionary<string, object>
        {
            ["gateway.addr"] = "0.0.0.0:10010",
            ["gateway.capacity"] = 2000L,
            ["gateway.nodelay"] = true,
        }));

        GatewayOptions gateway = store.Get<GatewayOptions>();
        Assert.Equal("0.0.0.0:10010", gateway.Addr);
        Assert.Equal(2000, gateway.Capacity);
        Assert.True(gateway.NoDelay);
        Assert.Equal("TCP", gateway.Protocol); // 未覆盖的项保持 bootstrap 组合值
    }

    [Fact]
    public void Overlay路径大小写不敏感()
    {
        var store = new ConfigStore();
        store.Set(new GatewayOptions());

        store.ApplyOverlay(new ConfigOverlay(new Dictionary<string, object> { ["GATEWAY.ADDR"] = "1.1.1.1:1" }));

        Assert.Equal("1.1.1.1:1", store.Get<GatewayOptions>().Addr);
    }

    [Fact]
    public void Overlay嵌套路径只动一个叶子()
    {
        var store = new ConfigStore();
        store.Set(new EmsOptions());

        store.ApplyOverlay(new ConfigOverlay(new Dictionary<string, object> { ["ems.persist.interval"] = 5 }));

        EmsOptions ems = store.Get<EmsOptions>();
        Assert.Equal(5, ems.Persist.Interval);
        Assert.False(ems.Persist.Immediate);
        Assert.True(ems.Protect);
    }

    [Fact]
    public void Overlay字典键路径按需构造子项()
    {
        var store = new ConfigStore();
        store.Set(new DataSourceOptions());

        store.ApplyOverlay(new ConfigOverlay(new Dictionary<string, object>
        {
            ["datasource.sources.main.host"] = "127.0.0.1:3306",
            ["datasource.sources.main.connections"] = 12,
        }));

        ConnectionOptions main = store.Get<DataSourceOptions>().Sources["main"];
        Assert.Equal("127.0.0.1:3306", main.Host);
        Assert.Equal(12, main.Connections);
    }

    [Fact]
    public void Overlay字符串数字转数值属性()
    {
        var store = new ConfigStore();
        store.Set(new GatewayOptions());

        store.ApplyOverlay(new ConfigOverlay(new Dictionary<string, object> { ["gateway.capacity"] = "12" }));

        Assert.Equal(12, store.Get<GatewayOptions>().Capacity);
    }

    [Fact]
    public void Overlay枚举大小写不敏感()
    {
        var store = new ConfigStore();
        store.Set(new LoggerOptions());

        store.ApplyOverlay(new ConfigOverlay(new Dictionary<string, object> { ["logger.level"] = "debug" }));

        Assert.Equal(LogLevel.Debug, store.Get<LoggerOptions>().Level);
    }

    [Fact]
    public void Overlay未知段抛错并提示已注册段()
    {
        var store = new ConfigStore();
        store.Set(new GatewayOptions());

        ConfigException e = Assert.Throws<ConfigException>(
            () => store.ApplyOverlay(new ConfigOverlay(new Dictionary<string, object> { ["nope.x"] = 1 })));
        Assert.Contains("gateway", e.Message);
    }

    [Fact]
    public void Overlay未知路径抛错()
    {
        var store = new ConfigStore();
        store.Set(new GatewayOptions());

        Assert.Throws<ConfigException>(
            () => store.ApplyOverlay(new ConfigOverlay(new Dictionary<string, object> { ["gateway.nosuch"] = 1 })));
    }

    [Fact]
    public void Overlay类型不匹配抛错()
    {
        var store = new ConfigStore();
        store.Set(new GatewayOptions());

        Assert.Throws<ConfigException>(
            () => store.ApplyOverlay(new ConfigOverlay(new Dictionary<string, object> { ["gateway.capacity"] = "abc" })));
    }

    [Fact]
    public void Overlay段内裸值抛错()
    {
        var store = new ConfigStore();

        Assert.Throws<ConfigException>(
            () => store.ApplyOverlay(new ConfigOverlay(new Dictionary<string, object> { ["name"] = "x" })));
    }
}

/// <summary>与 <see cref="GatewayOptions"/> 冲突的段名测试替身。</summary>
[ConfigSection("gateway")]
public sealed record AliasGatewayOptions
{
    public string Addr { get; init; } = "";
}
