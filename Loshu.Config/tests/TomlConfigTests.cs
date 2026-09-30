using System.Text;
using Xunit;

namespace Loshu.Config.Tests;

public class TomlConfigTests
{
    private static ConfigOverlay LoadText(string toml, ConfigVariables? variables = null)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(toml));
        return TomlConfig.Load(stream, variables);
    }

    [Fact]
    public void 展平段与类型()
    {
        ConfigOverlay overlay = LoadText("""
            [node]
            name = "game1001"
            id = 1001
            isdev = true

            [gateway]
            addr = "0.0.0.0:10010"
            capacity = 2000
            """);

        Assert.Equal("game1001", overlay.Values["node.name"]);
        Assert.Equal(1001L, overlay.Values["node.id"]);
        Assert.Equal(true, overlay.Values["node.isdev"]);
        Assert.Equal("0.0.0.0:10010", overlay.Values["gateway.addr"]);
        Assert.Equal(2000L, overlay.Values["gateway.capacity"]);
    }

    [Fact]
    public void 行内表展平()
    {
        ConfigOverlay overlay = LoadText("""
            [ems.binlog]
            exclude = { minor = true, log = true }
            """);

        Assert.Equal(true, overlay.Values["ems.binlog.exclude.minor"]);
        Assert.Equal(true, overlay.Values["ems.binlog.exclude.log"]);
    }

    [Fact]
    public void 字符串插值与默认值()
    {
        ConfigOverlay overlay = LoadText("""
            [datasource.main]
            host = "${DB_HOST}:3306"
            credential = "${DB_CRED}"
            database = "game${NODE_ID:-1001}"
            """, ConfigVariables.FromDictionary(new Dictionary<string, string>
            {
                ["DB_HOST"] = "127.0.0.1",
                ["DB_CRED"] = "xxx:yyy",
            }));

        Assert.Equal("127.0.0.1:3306", overlay.Values["datasource.main.host"]);
        Assert.Equal("xxx:yyy", overlay.Values["datasource.main.credential"]);
        Assert.Equal("game1001", overlay.Values["datasource.main.database"]);
    }

    [Fact]
    public void 未定义变量抛错()
        => Assert.Throws<ConfigException>(() => LoadText("[a]\nb = \"${MISSING}\""));

    [Fact]
    public void TOML语法错误包装为ConfigException()
        => Assert.Throws<ConfigException>(() => LoadText("[gateway\naddr = 1"));

    [Fact]
    public void 端到端_加载并织入Store()
    {
        ConfigOverlay overlay = LoadText("""
            [gateway]
            addr = "${HOST:-0.0.0.0}:10010"
            capacity = 2000
            nodelay = true

            [logger]
            level = "debug"
            """);

        var store = new ConfigStore();
        store.Set(new GatewayOptions());
        store.Set(new LoggerOptions());
        store.ApplyOverlay(overlay);

        GatewayOptions gateway = store.Get<GatewayOptions>();
        Assert.Equal("0.0.0.0:10010", gateway.Addr);
        Assert.Equal(2000, gateway.Capacity);
        Assert.True(gateway.NoDelay);
        Assert.Equal(LogLevel.Debug, store.Get<LoggerOptions>().Level);
    }
}
