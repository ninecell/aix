using System.Text;
using Xunit;

namespace Aix.Conf.Tests;

public class ConfigTests
{
    // 仓库 tests/ 下的真实节点配置文件（csproj 里 CopyToOutputDirectory 随测试部署）
    private static string ServerTomlPath => Path.Combine(AppContext.BaseDirectory, "server.toml");

    private static Config LoadServer(ConfigVariables? variables = null)
    {
        return Config.Load(ServerTomlPath, variables);
    }

    private static Config LoadTOML(string toml, ConfigVariables? variables = null, bool main = false)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(toml));
        return Config.Load(stream, variables, main);
    }

    // ---- 装载 ----

    [Fact]
    public void 装载_从磁盘装载节点配置文件_标量类型正确()
    {
        var config = LoadServer();
        Assert.Equal("game", config.Get("node.name"));
        Assert.Equal(1001L, config.Get("node.id"));
        Assert.Equal("game", config.Get("node.type"));
        Assert.Equal("pc", config.Get("node.platform"));
        Assert.True(config.Get("node.isdev") is true);
        Assert.Equal(9090L, config.Get("node.admin"));
    }

    [Fact]
    public void 装载_数组与内联表保留结构()
    {
        var config = LoadServer();
        var diversion = Assert.IsType<object[]>(config.Get("datasource.main.diversion"));
        Assert.Equal(new[] { "agent*", "*" }, diversion);

        var hosts = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object>>(config.Get("rpc.hosts"));
        Assert.Equal("0.0.0.0:10000", hosts["master"]);
        Assert.Equal("0.0.0.0:10001", hosts["localhost"]);
        Assert.Equal(5000L, config.Get("rpc.ping"));
    }

    [Fact]
    public void 装载_嵌套段路径大小写不敏感()
    {
        var config = LoadServer();
        Assert.Equal("127.0.0.1:3306", config.Get("datasource.main.host"));
        Assert.Equal("127.0.0.1:3306", config.Get("DATASOURCE.Main.Host"));
        Assert.Equal("sqlite:minor", config.Get("datasource.minor.database"));
    }

    [Fact]
    public void 装载_不存在的路径返回null或false()
    {
        var config = LoadServer();
        Assert.Null(config.Get("node.missing"));
        Assert.Null(config.Get("no.such.path"));
        Assert.False(config.TryGet("node.missing", out _));
        Assert.True(config.TryGet("node.id", out var value));
        Assert.Equal(1001L, value);
    }

    [Fact]
    public void 主配置_装载时登记Main_重复登记抛错()
    {
        // _main 是静态的，全测试集只有这里碰它；将来别的测试要用 main: true 得先加复位口子
        var config = LoadTOML("[node]\nname = \"game\"\n", main: true);

        Assert.Same(config, Config.Main);
        Assert.Equal("game", Config.Main.Get("node.name"));
        Assert.Throws<ConfigException>(() => LoadTOML("[node]\nname = \"again\"\n", main: true));
    }

    // ---- 路径写入 ----

    [Fact]
    public void 写入_更新已有键且不影响兄弟键()
    {
        var config = LoadServer();
        config.Set("node.admin", 9091L);
        Assert.Equal(9091L, config.Get("node.admin"));
        Assert.Equal(1001L, config.Get("node.id"));
    }

    [Fact]
    public void 写入_文件中不存在的段自动创建()
    {
        var config = LoadServer();
        config.Set("gateway.addr", "0.0.0.0:18001");
        config.Set("gateway.capacity", 1000L);
        Assert.Equal("0.0.0.0:18001", config.Get("gateway.addr"));
        Assert.Equal(1000L, config.Get("gateway.capacity"));
    }

    [Fact]
    public void 写入_部分对象只覆盖写出的键()
    {
        var config = LoadServer();
        config.Set("datasource.main", new { Host = "10.0.0.1:3306" });
        Assert.Equal("10.0.0.1:3306", config.Get("datasource.main.host"));
        Assert.Equal("root:123456", config.Get("datasource.main.credential"));
        Assert.Equal(10L, config.Get("datasource.main.connections"));
    }

    [Fact]
    public void 写入_对象深合并不影响其他子段()
    {
        var config = LoadServer();
        config.Set("datasource", new { Minor = new { DataFile = "minor2.db" } });
        Assert.Equal("minor2.db", config.Get("datasource.minor.datafile"));
        Assert.Equal("sqlite:minor", config.Get("datasource.minor.database"));
        Assert.Equal("127.0.0.1:3306", config.Get("datasource.main.host"));
    }

    [Fact]
    public void 写入_null值抛错()
    {
        var config = LoadServer();
        Assert.Throws<ConfigException>(() => config.Set("node", new { Name = (string?)null }));
    }

    // ---- 类型整体写入 ----

    [Fact]
    public void 类型写入_按约定段名分解全部属性()
    {
        var config = LoadServer();
        config.Set(new GatewayOptions { Addr = "127.0.0.1:20000" });
        Assert.Equal("127.0.0.1:20000", config.Get("gateway.addr"));
        Assert.Equal("TCP", config.Get("gateway.protocol"));
        Assert.Equal(1000, config.Get("gateway.capacity"));
    }

    [Fact]
    public void 类型写入_字典属性按键合并()
    {
        var config = LoadServer();
        config.Set(new RpcOptions { Ping = 3000, Hosts = new Dictionary<string, string> { ["master"] = "1.1.1.1:1" } });
        Assert.Equal(3000, config.Get("rpc.ping"));
        Assert.Equal("1.1.1.1:1", config.Get("rpc.hosts.master"));
        Assert.Equal("0.0.0.0:10001", config.Get("rpc.hosts.localhost"));
    }

    // ---- 类型绑定 ----

    [Fact]
    public void 绑定_node段_标量与枚举()
    {
        var node = LoadServer().Bind<NodeOptions>();
        Assert.Equal("game", node.Name);
        Assert.Equal(1001, node.Id);
        Assert.Equal(NodeType.Game, node.Type);
        Assert.Equal("pc", node.Platform);
        Assert.True(node.IsDev);
        Assert.Equal(9090, node.Admin);
    }

    [Fact]
    public void 绑定_datasource_字典子项与缺省默认()
    {
        var main = LoadServer().Bind<DataSourceOptions>().Sources["main"];
        Assert.Equal("127.0.0.1:3306", main.Host);
        Assert.Equal("root:123456", main.Credential);
        Assert.Equal("mysql:game", main.Database);
        Assert.Equal(10, main.Connections);
        Assert.Equal(new[] { "agent*", "*" }, main.Diversion);

        var minor = LoadServer().Bind<DataSourceOptions>().Sources["minor"];
        Assert.Equal("sqlite:minor", minor.Database);
        Assert.Equal("minor.db", minor.DataFile);
        // minor 没写 host/connections → 类型默认兜底
        Assert.Equal("", minor.Host);
        Assert.Equal(8, minor.Connections);
    }

    [Fact]
    public void 绑定_rpc_内联表字符串字典()
    {
        var rpc = LoadServer().Bind<RpcOptions>();
        Assert.Equal("0.0.0.0:10000", rpc.Hosts["master"]);
        Assert.Equal("0.0.0.0:10001", rpc.Hosts["localhost"]);
        Assert.Equal(5000, rpc.Ping);
    }

    [Fact]
    public void 绑定_段不存在返回全默认实例()
    {
        var gateway = LoadServer().Bind<GatewayOptions>();
        Assert.Equal("TCP", gateway.Protocol);
        Assert.Equal("0.0.0.0:0", gateway.Addr);
        Assert.Equal(1000, gateway.Capacity);
    }

    [Fact]
    public void 绑定_字符串标量转数值()
    {
        var config = LoadServer();
        config.Set("rpc.ping", "3000");
        Assert.Equal(3000, config.Bind<RpcOptions>().Ping);
    }

    [Fact]
    public void 绑定_值类型不匹配抛错()
    {
        var config = LoadServer();
        config.Set("node.admin", "not-a-number");
        Assert.Throws<ConfigException>(() => config.Bind<NodeOptions>());
    }

    [Fact]
    public void 绑定_段内未知键抛错()
    {
        var config = LoadTOML("[node]\nfoo = 1\n");
        var e = Assert.Throws<ConfigException>(() => config.Bind<NodeOptions>());
        Assert.Equal("node", e.Path);
    }

    // ---- 变量插值与语法错误（合成内容，覆盖真实文件覆盖不到的分支）----

    [Fact]
    public void 装载_字符串值做变量插值()
    {
        var variables = ConfigVariables.FromDictionary(
            new Dictionary<string, string> { ["DB_USER"] = "u", ["DB_PASS"] = "p" });
        var config = LoadTOML("""
                              [datasource.main]
                              host = "${DB_HOST:-127.0.0.1}:3306"
                              credential = "${DB_USER}:${DB_PASS}"
                              """, variables);
        Assert.Equal("127.0.0.1:3306", config.Get("datasource.main.host"));
        Assert.Equal("u:p", config.Get("datasource.main.credential"));
    }

    [Fact]
    public void 装载_未定义变量抛错()
    {
        Assert.Throws<ConfigException>(() => LoadTOML("[node]\nname = \"${MISSING}\"\n"));
    }

    [Fact]
    public void 装载_语法错误包装为ConfigException()
    {
        Assert.Throws<ConfigException>(() => LoadTOML("[node\nname = 1\n"));
    }

    // ---- 端到端 ----

    [Fact]
    public void 端到端_装载_程序改写_类型绑定()
    {
        var config = LoadServer();
        config.Set("datasource.main.connections", 20L);
        var main = config.Bind<DataSourceOptions>().Sources["main"];
        Assert.Equal(20, main.Connections);
        Assert.Equal("127.0.0.1:3306", main.Host);
    }

    // ---- 线程安全 ----

    [Fact]
    public void 线程安全_并发写与读不丢数据不抛错()
    {
        var config = LoadServer();
        const int writers = 4;
        const int iterations = 200;
        var threads = new Thread[writers];
        Exception? failure = null;
        for (var w = 0; w < writers; w++)
        {
            var writer = w;
            threads[w] = new Thread(() =>
            {
                try
                {
                    for (var i = 0; i < iterations; i++) config.Set($"stress.k{writer}", i);
                }
                catch (Exception e)
                {
                    Volatile.Write(ref failure, e);
                }
            });
        }

        foreach (var t in threads) t.Start();
        // 写线程跑的同时主线程持续读路径与整体绑定，读写全程并发
        while (threads.Any(t => t.IsAlive))
        {
            Assert.Equal("127.0.0.1:3306", config.Get("datasource.main.host"));
            _ = config.Bind<RpcOptions>();
        }

        foreach (var t in threads) t.Join();
        Assert.Null(failure);
        for (var w = 0; w < writers; w++) Assert.Equal(iterations - 1, config.Get($"stress.k{w}"));
    }

    [Fact]
    public void 线程安全_写入后旧段引用仍是写前快照()
    {
        var config = LoadServer();
        var before = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object>>(config.Get("rpc"));
        config.Set("rpc.ping", 3000L);
        // 旧引用看到的是写前快照，树里已是新值
        Assert.Equal(5000L, before["ping"]);
        Assert.Equal(3000L, config.Get("rpc.ping"));
    }
}
