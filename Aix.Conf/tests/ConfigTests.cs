using System.Text;
using Xunit;

namespace Aix.Conf.Tests;

// 用节点配置和独立的配置片段验证加载、读写、校验及样本生成。
public class ConfigTests
{
    // 测试项目会把 tests/server.toml 复制到输出目录，供文件加载测试使用。
    private static string ServerTomlPath => Path.Combine(AppContext.BaseDirectory, "server.toml");

    // 每次从同一份节点配置创建独立空间，避免写入操作影响其他测试。
    private static Space LoadServer(LoadOptions? options = null)
    {
        return Config.Load(ServerTomlPath, options);
    }

    // 从内存加载配置片段，便于单独构造边界情况和错误输入。
    private static Space LoadTOML(string toml, LoadOptions? options = null)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(toml));
        return Config.Load(stream, options);
    }

    // 把配置写到独立的临时目录，便于按完整路径判断是否重复加载。
    private static string WriteTemp(string name, string toml)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"aix-conf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, toml);
        return path;
    }

    // 为每个测试生成独立的空间名。空间表由整个进程共享，测试结束后无法注销。
    private static string NewSpace()
    {
        return $"s{Guid.NewGuid():N}";
    }

    // ---- 装载 ----

    [Fact]
    public void 装载_从磁盘装载节点配置_标量类型正确()
    {
        var config = LoadServer();
        Assert.Equal("game", config.Get<string>("node.name"));
        Assert.Equal(1001L, config.Get<long>("node.id"));
        Assert.Equal(1001, config.Get<int>("node.id"));
        Assert.Equal("game", config.Get<string>("node.type"));
        Assert.Equal("pc", config.Get<string>("node.platform"));
        Assert.True(config.Get<bool>("node.isdev"));
        Assert.Equal(9090, config.Get<int>("node.admin"));
    }

    [Fact]
    public void 装载_数组与内联表读成目标类型()
    {
        var config = LoadServer();
        Assert.Equal(new[] { "agent*", "*" }, config.Get<string[]>("datasource.main.diversion"));

        var hosts = config.Get<Dictionary<string, string>>("rpc.hosts");
        Assert.Equal("0.0.0.0:10000", hosts["master"]);
        Assert.Equal("0.0.0.0:10001", hosts["localhost"]);
        Assert.Equal(5000, config.Get<int>("rpc.ping"));
    }

    [Fact]
    public void 装载_嵌套段路径大小写不敏感()
    {
        var config = LoadServer();
        Assert.Equal("127.0.0.1:3306", config.Get<string>("datasource.main.host"));
        Assert.Equal("127.0.0.1:3306", config.Get<string>("DATASOURCE.Main.Host"));
        Assert.Equal("sqlite:minor", config.Get<string>("datasource.minor.database"));
    }

    [Fact]
    public void 读取_不存在的路径Get抛错TryGet返回false()
    {
        var config = LoadServer();
        Assert.Throws<ConfigException>(() => config.Get<string>("node.missing"));
        Assert.Throws<ConfigException>(() => config.Get<int>("no.such.path"));
        Assert.False(config.TryGet("node.missing", out string? _));
        Assert.True(config.TryGet("node.id", out long id));
        Assert.Equal(1001L, id);
    }

    [Fact]
    public void 读取_段配到标量类型报错()
    {
        var config = LoadServer();
        var e = Assert.Throws<ConfigException>(() => config.Get<int>("node"));
        Assert.Equal("node", e.Path);
    }

    // ---- 空间 ----

    [Fact]
    public void 空间_装载后随处可取_名字不分大小写()
    {
        var file = WriteTemp("a.toml", "[node]\nname = \"game\"\n");
        var space = NewSpace();
        var config = Config.Load(space, file);

        Assert.Same(config, Config.Space(space));
        Assert.Same(config, Config.Space(space.ToUpperInvariant()));
        Assert.Equal("game", Config.Space(space).Get<string>("node.name"));
        Assert.Equal(space, config.Name);
        Assert.Equal(new[] { Path.GetFullPath(file) }, config.Files);
        Assert.Contains(space, Config.Spaces());
    }

    [Fact]
    public void 空间_同一空间装不同文件_合并且后者只盖写出的键()
    {
        var baseFile = WriteTemp("base.toml", "[node]\nname = \"game\"\nid = 1\nadmin = 8080\n");
        var nodeFile = WriteTemp("node.toml", "[node]\nid = 2\n[gateway]\naddr = \"0.0.0.0:1\"\n");
        var space = NewSpace();
        var config = Config.Load(space, baseFile);

        var merged = Config.Load(space, nodeFile);

        Assert.Same(config, merged);
        Assert.Equal("game", config.Get<string>("node.name"));
        Assert.Equal(2, config.Get<int>("node.id"));
        Assert.Equal(8080, config.Get<int>("node.admin"));
        Assert.Equal("0.0.0.0:1", config.Get<string>("gateway.addr"));
        Assert.Equal(new[] { Path.GetFullPath(baseFile), Path.GetFullPath(nodeFile) }, config.Files);
    }

    [Fact]
    public void 空间_同一个文件装两遍抛错()
    {
        var file = WriteTemp("dup.toml", "[node]\nname = \"x\"\n");
        var space = NewSpace();
        Config.Load(space, file);

        Assert.Throws<ConfigException>(() => Config.Load(space, file));
    }

    [Fact]
    public void 空间_路径写法不同但指同一个文件也算重复()
    {
        var file = WriteTemp("dup2.toml", "[node]\nname = \"x\"\n");
        var space = NewSpace();
        Config.Load(space, file);

        // WriteTemp 返回带目录的完整路径。多加一层当前目录，文件本身不变。
        var alias = Path.Combine(Path.GetDirectoryName(file)!, "." + Path.DirectorySeparatorChar, "dup2.toml");
        Assert.Throws<ConfigException>(() => Config.Load(space, alias));
    }

    [Fact]
    public void 空间_没装载过的空间抛错()
    {
        Assert.Throws<ConfigException>(() => Config.Space(NewSpace()));
    }

    [Fact]
    public void 空间_临时装载不进空间表()
    {
        var config = LoadServer();

        Assert.Equal("", config.Name);
        Assert.DoesNotContain("", Config.Spaces());
        Assert.Throws<ConfigException>(() => Config.Space(""));
    }

    [Fact]
    public void 空间_同一个文件装进不同空间各算各的()
    {
        var file = WriteTemp("shared.toml", "[node]\nname = \"x\"\n");
        var first = Config.Load(NewSpace(), file);
        var second = Config.Load(NewSpace(), file);

        Assert.NotSame(first, second);
        Assert.Equal("x", first.Get<string>("node.name"));
        Assert.Equal("x", second.Get<string>("node.name"));
    }

    // ---- 路径写入 ----

    [Fact]
    public void 写入_更新已有键且不影响兄弟键()
    {
        var config = LoadServer();
        config.Set("node.admin", 9091L);
        Assert.Equal(9091, config.Get<int>("node.admin"));
        Assert.Equal(1001L, config.Get<long>("node.id"));
    }

    [Fact]
    public void 写入_文件中不存在的段自动创建()
    {
        var config = LoadServer();
        config.Set("gateway.addr", "0.0.0.0:18001");
        config.Set("gateway.capacity", 1000L);
        Assert.Equal("0.0.0.0:18001", config.Get<string>("gateway.addr"));
        Assert.Equal(1000, config.Get<int>("gateway.capacity"));
    }

    [Fact]
    public void 写入_部分对象只覆盖写出的键()
    {
        var config = LoadServer();
        config.Set("datasource.main", new { Host = "10.0.0.1:3306" });
        Assert.Equal("10.0.0.1:3306", config.Get<string>("datasource.main.host"));
        Assert.Equal("root:123456", config.Get<string>("datasource.main.credential"));
        Assert.Equal(10, config.Get<int>("datasource.main.connections"));
    }

    [Fact]
    public void 写入_对象深合并不影响其他子段()
    {
        var config = LoadServer();
        config.Set("datasource", new { Minor = new { DataFile = "minor2.db" } });
        Assert.Equal("minor2.db", config.Get<string>("datasource.minor.datafile"));
        Assert.Equal("sqlite:minor", config.Get<string>("datasource.minor.database"));
        Assert.Equal("127.0.0.1:3306", config.Get<string>("datasource.main.host"));
    }

    [Fact]
    public void 写入_null值抛错()
    {
        var config = LoadServer();
        Assert.Throws<ConfigException>(() => config.Set("node", new { Name = (string?)null }));
    }

    [Fact]
    public void 写入_Section实例段名不进树_写后仍可整段读回()
    {
        var config = LoadTOML("[extra]\nname = \"x\"\n");

        config.Set("extra", new ExtraOptions { Name = "y" });

        var extra = config.Get<ExtraOptions>("extra"); // SectionName 是只读属性，若写进配置，整段就无法读回。
        Assert.Equal("y", extra.Name);
        Assert.Equal("extra", extra.SectionName);
    }

    // ---- 校验与样本 ----

    [Fact]
    public void 校验_必填缺失_一次报全()
    {
        // Name 保留空字符串，Host 只填空格，确认一次校验能指出两处问题。
        var ok = new TemplateOptions { Host = "   " }.Validate(out var messages);

        Assert.False(ok);
        Assert.Equal(new[] { "'tpl.name' is required", "'tpl.host' is required" }, messages);
    }

    [Fact]
    public void 校验_必填齐全_通过()
    {
        // 特意把必填的连接数设为 0，区分缺少配置和数值范围检查。
        var ok = new TemplateOptions { Name = "game", Host = "10.0.0.1", Connections = 0 }
            .Validate(out var messages);

        Assert.True(ok);
        Assert.Empty(messages);
    }

    [Fact]
    public void 样本_注释加声明默认值_子表后置()
    {
        // 特意改掉实例的 Name，以区分属性默认值和当前值。
        // 样本和多行字符串的换行可能来自不同平台，比较前统一换行。
        var text = new TemplateOptions { Name = "被覆盖的值" }.Sample()
            .Replace("\r\n", "\n").TrimEnd('\n');

        Assert.Equal("""
            [tpl]
            # 服务器名（必填）
            name = ""
            # 服务地址（必填）
            host = ""
            # 平台
            platform = "pc"
            # 节点类型
            type = "Game"
            # 连接数（必填）
            connections = 8
            # 标签
            tags = ["a", "b"]
            # 备注
            note = "a\"b\\c\td"
            hidden = "h"

            # 集群表
            [tpl.cluster]
            "db.server" = "10.0.0.2"
            game = "10.0.0.1"
            """.Replace("\r\n", "\n"), text);
    }

    [Fact]
    public void 样本_无参构造缺失_退回实例值()
    {
        var text = new NoDefaultOptions("v").Sample().Replace("\r\n", "\n");
        Assert.Contains("[nodefault]", text);
        Assert.Contains("label = \"v\"", text);
    }

    [Fact]
    public void 样本_中文值_原样进toml_装回读出同值()
    {
        var sample = new ChineseOptions().Sample();

        // 中文可以直接写进字符串，不必转成 \uXXXX。
        Assert.Contains("name = \"游戏服一区\"", sample);
        Assert.Contains("\"中心\" = \"10.0.0.1\"", sample); // 中文键必须加引号。
        Assert.Contains("# 服务器名，中文照常", sample);

        // 重新加载样本，确认引号没有改变中文键名。
        var back = LoadTOML(sample).Get<ChineseOptions>();
        Assert.Equal("游戏服一区", back.Name);
        Assert.Equal("10.0.0.1", back.Cluster["中心"]);
    }

    [Fact]
    public void 样本_多行Desc_逐行加井号_空行只出井号()
    {
        // 说明中夹着空行，检查空行前的注释标记是否也保留。
        var text = new MultilineOptions().Sample().Replace("\r\n", "\n");

        Assert.Contains("# first line\n#\n# last line\nname = \"v\"", text);
    }

    [Fact]
    public void 样本_显式回车换行Desc_归一后逐行注释()
    {
        // 排除平台换行后，若还有回车符，说明原文中的回车被重复写入。
        var text = new CrlfOptions().Sample().Replace("\r\n", "\n");

        Assert.Contains("# first\n# second\nname = \"v\"", text);
        Assert.DoesNotContain("\r", text);
    }

    [Fact]
    public void 样本_标量类型全族_各自按toml写法输出()
    {
        // 日期和时间不加引号时可能被解析成日期或时间值，而不是字符串。
        var text = new ScalarOptions().Sample().Replace("\r\n", "\n").TrimEnd('\n');

        Assert.Equal("""
            [scalar]
            letter = "A"
            flag = false
            id = "01234567-89ab-cdef-0123-456789abcdef"
            moment = "2026-11-07T09:30:05.0000000Z"
            shifted = "2026-11-07T09:30:05.0000000+08:00"
            day = "2026-11-07"
            clock = "09:30:05.0000000"
            span = "01:02:03"
            ratio = 1.5
            amount = 12.75
            big = 9000000000
            """.Replace("\r\n", "\n"), text);
    }

    [Fact]
    public void 样本_null默认值与复杂元素数组不进样本_空数组出空数组()
    {
        var text = new SkipOptions().Sample().Replace("\r\n", "\n").TrimEnd('\n');

        Assert.Equal("""
            [skip]
            tags = []
            """.Replace("\r\n", "\n"), text);
    }

    [Fact]
    public void 样本_无参构造抛异常_退回实例值()
    {
        // 用带参构造函数创建实例，确保只有生成样本时调用的无参构造函数会抛出异常。
        var text = new ThrowingOptions("v").Sample().Replace("\r\n", "\n");

        Assert.Contains("[throwing]", text);
        Assert.Contains("label = \"v\"", text);
    }

    // ---- 段读取 ----

    [Fact]
    public void 段读取_node段_标量与枚举()
    {
        var node = LoadServer().Get<NodeOptions>("node");
        Assert.Equal("game", node.Name);
        Assert.Equal(1001, node.Id);
        Assert.Equal(NodeType.Game, node.Type);
        Assert.Equal("pc", node.Platform);
        Assert.True(node.IsDev);
        Assert.Equal(9090, node.Admin);
    }

    [Fact]
    public void 段读取_键不定的子段整表读成字典()
    {
        var sources = LoadServer().Get<Dictionary<string, ConnectionOptions>>("datasource");

        var main = sources["main"];
        Assert.Equal("127.0.0.1:3306", main.Host);
        Assert.Equal("root:123456", main.Credential);
        Assert.Equal("mysql:game", main.Database);
        Assert.Equal(10, main.Connections);
        Assert.Equal(new[] { "agent*", "*" }, main.Diversion);

        var minor = sources["minor"];
        Assert.Equal("sqlite:minor", minor.Database);
        Assert.Equal("minor.db", minor.DataFile);
        // minor 未配置 host 和 connections，应保留属性默认值。
        Assert.Equal("", minor.Host);
        Assert.Equal(8, minor.Connections);
    }

    [Fact]
    public void 段读取_rpc_内联表字符串字典()
    {
        var rpc = LoadServer().Get<RpcOptions>("rpc");
        Assert.Equal("0.0.0.0:10000", rpc.Hosts["master"]);
        Assert.Equal("0.0.0.0:10001", rpc.Hosts["localhost"]);
        Assert.Equal(5000, rpc.Ping);
    }

    [Fact]
    public void 段读取_段不存在抛错TryGet为false()
    {
        var config = LoadServer();
        Assert.Throws<ConfigException>(() => config.Get<GatewayOptions>("gateway"));
        Assert.False(config.TryGet<GatewayOptions>("gateway", out _));
    }

    [Fact]
    public void 段读取_字符串标量转数值()
    {
        var config = LoadServer();
        config.Set("rpc.ping", "3000");
        Assert.Equal(3000, config.Get<RpcOptions>("rpc").Ping);
    }

    [Fact]
    public void 段读取_值类型不匹配抛错()
    {
        var config = LoadServer();
        config.Set("node.admin", "not-a-number");
        Assert.Throws<ConfigException>(() => config.Get<NodeOptions>("node"));
    }

    [Fact]
    public void 段读取_段内未知键抛错()
    {
        var config = LoadTOML("[node]\nfoo = 1\n");
        var e = Assert.Throws<ConfigException>(() => config.Get<NodeOptions>("node"));
        Assert.Equal("node", e.Path);
    }

    [Fact]
    public void 段读取_继承Section的段_未知键收进Extra()
    {
        var config = LoadTOML("[extra]\nname = \"x\"\nweight = 2\ntags = \"a,b\"\n");
        var extra = config.Get<ExtraOptions>("extra");

        Assert.Equal("x", extra.Name);
        Assert.Equal("extra", extra.SectionName); // 段名是类型声明的，不从配置里读
        Assert.Equal(2L, extra.Extra["weight"]);
        Assert.Equal(2, extra.Get<int>("weight"));
        Assert.Equal("a,b", extra.Get<string>("tags"));
        Assert.Equal(9, extra.Get("missing", 9));
    }

    [Fact]
    public void 段读取_无路径重载_段名从类型上取()
    {
        var config = LoadTOML("[extra]\nname = \"x\"\n");
        var extra = config.Get<ExtraOptions>();
        Assert.Equal("x", extra.Name);
    }

    [Fact]
    public void 段读取_无路径重载_段不存在仍报路径错()
    {
        var config = LoadTOML("");
        var e = Assert.Throws<ConfigException>(() => config.Get<ExtraOptions>());
        Assert.Equal("extra", e.Path);
    }

    [Fact]
    public void 段读取_无路径TryGet_段不存在返回false()
    {
        var config = LoadTOML("");
        Assert.False(config.TryGet<ExtraOptions>(out var extra));
        Assert.Null(extra);
    }

    // 用空段名区分类型声明错误和配置缺段。
    private sealed record EmptyNameOptions : Section
    {
        public override string SectionName => "";

        public string Name { get; init; } = "";
    }

    [Fact]
    public void 段读取_无路径重载_空段名门口拦下()
    {
        var config = LoadTOML("");
        // 段名在静态字段首次初始化时校验，因此具体的配置错误会被包装在类型初始化异常中。
        var e = Assert.Throws<TypeInitializationException>(() => config.Get<EmptyNameOptions>());
        var inner = Assert.IsType<ConfigException>(e.InnerException);
        Assert.Contains("EmptyNameOptions", inner.Message);
    }

    [Fact]
    public void 装载_点路径存成嵌套表_不是平键()
    {
        // 只读 A.B.C 无法判断键是否分层存储，还要确认每一层都能列出直接子段。
        var config = LoadTOML("A.B.C = 1\nA.B.D = 2\nZ.X.Y = 3\nA.K = 4\n");

        Assert.Equal(new[] { "A", "Z" }, config.Sections().OrderBy(n => n).ToArray());
        Assert.Equal(new[] { "B" }, config.Sections("A")); // K 是标量，不算子段。
        Assert.Empty(config.Sections("A.B"));
        Assert.Equal(new[] { "X" }, config.Sections("Z"));
        Assert.Equal(1L, config.Get<long>("A.B.C"));
        Assert.Equal(4L, config.Get<long>("A.K"));
    }

    // ---- 段枚举 ----

    [Fact]
    public void 段枚举_列顶层段与子段_只认表()
    {
        var config = LoadServer();
        Assert.Equal(new[] { "datasource", "node", "rpc" }, config.Sections().OrderBy(n => n).ToArray());
        Assert.Equal(new[] { "main", "minor" }, config.Sections("datasource").OrderBy(n => n).ToArray());
        Assert.Equal(new[] { "hosts" }, config.Sections("rpc")); // 内联表也是子段
        Assert.Empty(config.Sections("node")); // 全是标量键，没有子段
    }

    [Fact]
    public void 段枚举_路径不存在抛错()
    {
        var config = LoadServer();
        Assert.Throws<ConfigException>(() => config.Sections("no.such"));
    }

    // ---- 变量展开与语法错误 ----

    [Fact]
    public void 装载_字符串里的变量替换成变量值()
    {
        var options = new LoadOptions
        {
            Variables = Variables.FromDictionary(
                new Dictionary<string, string> { ["DB_USER"] = "u", ["DB_PASS"] = "p" })
        };
        var config = LoadTOML("""
                              [datasource.main]
                              host = "${DB_HOST:-127.0.0.1}:3306"
                              credential = "${DB_USER}:${DB_PASS}"
                              """, options);
        Assert.Equal("127.0.0.1:3306", config.Get<string>("datasource.main.host"));
        Assert.Equal("u:p", config.Get<string>("datasource.main.credential"));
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

    [Fact]
    public void 装载_同一个键写两遍_报错带出处行列()
    {
        // Tomlyn 直接读表会保留后写的值。这里要确认能定位到第二次定义的位置。
        var file = WriteTemp("dup.toml", "[apps]\ngame = [\"a.dll\"]\ngame = [\"b.dll\"]\n");

        var e = Assert.Throws<ConfigException>(() => Config.Load(file));
        Assert.Contains("already defined", e.Message);
        Assert.Contains("dup.toml(3,1)", e.Message);
    }

    [Fact]
    public void 装载_同一层只差大小写的两个键_报错()
    {
        // TOML 区分大小写，配置查找却不区分。若不报错，两个合法的键就会互相覆盖。
        var e = Assert.Throws<ConfigException>(() => LoadTOML("[apps]\ngame = [\"a.dll\"]\nGame = [\"b.dll\"]\n"));
        Assert.Contains("\"apps.Game\" differs only in case from \"apps.game\"", e.Message);
    }

    [Fact]
    public void 装载_不同层里大小写写法不同的键_照常装载()
    {
        var config = LoadTOML("[a]\nport = 1\n[b]\nPort = 2\n");
        Assert.Equal(1, config.Get<int>("a.port"));
        Assert.Equal(2, config.Get<int>("b.port"));
    }

    [Fact]
    public void 装载_一处错误连带多条_只报第一条加条数()
    {
        // 故意漏掉段名的右括号，让同一处笔误触发多条诊断。
        var e = Assert.Throws<ConfigException>(() => LoadTOML("[node\nname = 1\n"));
        Assert.Matches(@"\(and \d+ more\)$", e.Message);
    }

    [Theory]
    // 嵌套超过解析器的 64 层上限时，Tomlyn 会直接抛出 TomlException。
    [InlineData("deep")]
    // 字符串中的反斜杠位于文件末尾时，Tomlyn 会抛出 ArgumentOutOfRangeException。
    [InlineData("tail")]
    public void 装载_解析器自己抛的错_也包成ConfigException(string kind)
    {
        var toml = kind == "deep"
            ? "a = " + new string('[', 100) + new string(']', 100) + "\n"
            : "[node]\nname = 1\nbad line\npath = \"D:\\logs\\";
        Assert.Throws<ConfigException>(() => LoadTOML(toml));
    }

    [Theory]
    // 用“中”的 GBK 编码字节模拟错误编码，避免解码器用替换字符掩盖问题。
    [InlineData(false)]
    // 加上 UTF-8 字节序标记后，同样的非法字节仍应被拒绝。
    [InlineData(true)]
    public void 装载_不是UTF8的文件_报错说清楚(bool bom)
    {
        byte[] gbk = [.. Encoding.UTF8.GetBytes("[node]\nname = \""), 0xD6, 0xD0, .. Encoding.UTF8.GetBytes("\"\n")];
        using var stream = new MemoryStream(bom ? [0xEF, 0xBB, 0xBF, .. gbk] : gbk);

        var e = Assert.Throws<ConfigException>(() => Config.Load(stream));
        Assert.Contains("not valid UTF-8", e.Message);
    }

    [Fact]
    public void 装载_UTF16的文件_报错说清楚()
    {
        // 即使字节序标记能识别出 UTF-16，也不能自动切换编码。
        byte[] utf16 = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("[node]\nname = 1\n")];
        using var stream = new MemoryStream(utf16);

        var e = Assert.Throws<ConfigException>(() => Config.Load(stream));
        Assert.Contains("not valid UTF-8", e.Message);
    }

    [Fact]
    public void 装载_带BOM的UTF8文件_照常装载()
    {
        using var stream = new MemoryStream([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("[node]\nname = \"中文\"\n")]);
        Assert.Equal("中文", Config.Load(stream).Get<string>("node.name"));
    }

    // ---- 端到端 ----

    [Fact]
    public void 端到端_装载_程序改写_段读取()
    {
        var config = LoadServer();
        config.Set("datasource.main.connections", 20L);
        var main = config.Get<Dictionary<string, ConnectionOptions>>("datasource")["main"];
        Assert.Equal(20, main.Connections);
        Assert.Equal("127.0.0.1:3306", main.Host);
    }

    // ---- 线程安全 ----

    [Fact]
    public void 线程安全_并发写与读不丢数据不抛错()
    {
        var config = LoadServer();
        // 各线程更新同一段中的不同键，避免正常的同键覆盖掩盖并发写入丢失。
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
        // 读取本次写入不涉及的配置，便于判断并发更新是否影响其他段。
        while (threads.Any(t => t.IsAlive))
        {
            Assert.Equal("127.0.0.1:3306", config.Get<string>("datasource.main.host"));
            _ = config.Get<RpcOptions>("rpc");
        }

        foreach (var t in threads) t.Join();
        Assert.Null(failure);
        for (var w = 0; w < writers; w++) Assert.Equal(iterations - 1, config.Get<int>($"stress.k{w}"));
    }

    [Fact]
    public void 线程安全_读到的段是读那一刻的样子_之后的写不影响它()
    {
        var config = LoadServer();
        var before = config.Get<Dictionary<string, object>>("rpc");
        config.Set("rpc.ping", 3000L);
        Assert.Equal(5000L, before["ping"]);
        Assert.Equal(3000L, config.Get<long>("rpc.ping"));
    }
}
