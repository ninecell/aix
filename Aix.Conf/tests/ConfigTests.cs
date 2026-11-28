using System.Text;
using Xunit;

namespace Aix.Conf.Tests;

public class ConfigTests
{
    // 仓库 tests/ 下的真实节点配置文件（csproj 里 CopyToOutputDirectory 随测试部署）
    private static string ServerTomlPath => Path.Combine(AppContext.BaseDirectory, "server.toml");

    private static Space LoadServer(LoadOptions? options = null)
    {
        return Config.Load(ServerTomlPath, options);
    }

    private static Space LoadTOML(string toml, LoadOptions? options = null)
    {
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(toml));
        return Config.Load(stream, options);
    }

    // 空间装载要认真实文件路径（挡同一个文件装两遍），测试往临时目录写
    private static string WriteTemp(string name, string toml)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"aix-conf-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        File.WriteAllText(path, toml);
        return path;
    }

    // 每个空间测试用自己的空间名，互不干扰（登记表是进程级静态的，测完也没法摘掉）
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
        Assert.Equal(space, config.Name); // 容器带着自己的空间名
        Assert.Equal(new[] { Path.GetFullPath(file) }, config.Files); // 来源文件按装载顺序记着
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
        Assert.Equal("game", config.Get<string>("node.name")); // 先装文件里没被盖的键还在
        Assert.Equal(2, config.Get<int>("node.id")); // 后装的盖掉同键
        Assert.Equal(8080, config.Get<int>("node.admin")); // 后装文件没写的键不动
        Assert.Equal("0.0.0.0:1", config.Get<string>("gateway.addr")); // 新段并进来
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
        var config = LoadServer(); // 只给文件名：临时容器，谁装载谁拿着

        Assert.Equal("", config.Name); // 名字是空串
        Assert.DoesNotContain("", Config.Spaces()); // 不在空间表里，Config.Space("") 取不到它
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

        var extra = config.Get<ExtraOptions>("extra"); // 若段名进了树，这里会抛 not writable
        Assert.Equal("y", extra.Name);
        Assert.Equal("extra", extra.SectionName);
    }

    // ---- 校验与样本 ----

    [Fact]
    public void 校验_必填缺失_一次报全()
    {
        // Name 是空串、Host 是纯空白：两种"缺"都要报，且一次报全
        var ok = new TemplateOptions { Host = "   " }.Validate(out var messages);

        Assert.False(ok);
        Assert.Equal(new[] { "'tpl.name' is required", "'tpl.host' is required" }, messages);
    }

    [Fact]
    public void 校验_必填齐全_通过()
    {
        // Connections 是值类型，标了 Required 也不查——给 0（若被查就必挂）锁死这个语义
        var ok = new TemplateOptions { Name = "game", Host = "10.0.0.1", Connections = 0 }
            .Validate(out var messages);

        Assert.True(ok);
        Assert.Empty(messages);
    }

    [Fact]
    public void 样本_注释加声明默认值_子表后置()
    {
        // 传入实例的 Name 故意覆盖过：样本要的是声明时的默认值，不是实例值
        // 行尾归一化：样本用平台行尾，比较用 LF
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
        // 只有带参构造的类型造不出"声明默认值"，退回当前实例的值，样本照样出
        var text = new NoDefaultOptions("v").Sample().Replace("\r\n", "\n");
        Assert.Contains("[nodefault]", text);
        Assert.Contains("label = \"v\"", text);
    }

    [Fact]
    public void 样本_中文值_原样进toml_装回读出同值()
    {
        var sample = new ChineseOptions().Sample();

        // 中文默认值原样落进样本：toml 基本串只禁控制字符，中文不该被转成 \uXXXX
        Assert.Contains("name = \"游戏服一区\"", sample);
        Assert.Contains("\"中心\" = \"10.0.0.1\"", sample); // 中文键不是合法裸键，加引号后仍是合法 toml
        Assert.Contains("# 服务器名，中文照常", sample); // 说明注释行也照常出中文

        // 样本本身是合法 toml：装回来整段绑定，值一字不差
        var back = LoadTOML(sample).Get<ChineseOptions>();
        Assert.Equal("游戏服一区", back.Name);
        Assert.Equal("10.0.0.1", back.Cluster["中心"]);
    }

    [Fact]
    public void 样本_多行Desc_逐行加井号_空行只出井号()
    {
        // Desc 值带换行（源文件是 CRLF 时 raw string 会原样带 \r\n）：逐行加 # 前缀，空行只出一个 #，
        // 否则第二行起裸进 toml 就不是注释了；整份样本先归一 \r\n 再比，期望串用显式 \n
        var text = new MultilineOptions().Sample().Replace("\r\n", "\n");

        Assert.Contains("# first line\n#\n# last line\nname = \"v\"", text);
    }

    [Fact]
    public void 样本_显式回车换行Desc_归一后逐行注释()
    {
        // 归一完的整份样本里不允许再出现 \r（值里的 \r 由 Quote 转义成字面 \\r，注释走这里的归一）
        var text = new CrlfOptions().Sample().Replace("\r\n", "\n");

        Assert.Contains("# first\n# second\nname = \"v\"", text);
        Assert.DoesNotContain("\r", text);
    }

    [Fact]
    public void 样本_标量类型全族_各自按toml写法输出()
    {
        // char/Guid/日期时间族/TimeSpan 出带引号串（"O"/"c" 格式），数值裸出；
        // DateOnly/TimeOnly 不加引号的裸串要么不是合法 toml 值，要么被解析成本地日期/时间而非字符串，往返就断了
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
            """.Replace("\r\n", "\n"), text); // Absent 是 null 没出，Nodes 元素是对象整键没出
    }

    [Fact]
    public void 样本_无参构造抛异常_退回实例值()
    {
        // "没有无参构造"退路已有 NoDefaultOptions 锁；这条锁的是"无参构造存在但自己抛了"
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
        // minor 没写 host/connections → 类型默认值补上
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
        Assert.Equal(9, extra.Get("missing", 9)); // key 不存在走默认
    }

    [Fact]
    public void 段读取_无路径重载_段名从类型上取()
    {
        var config = LoadTOML("[extra]\nname = \"x\"\n");
        var extra = config.Get<ExtraOptions>(); // 不传路径，读 ExtraOptions 声明的 "extra" 段
        Assert.Equal("x", extra.Name);
    }

    [Fact]
    public void 段读取_无路径重载_段不存在仍报路径错()
    {
        var config = LoadTOML("");
        var e = Assert.Throws<ConfigException>(() => config.Get<ExtraOptions>());
        Assert.Equal("extra", e.Path); // 报错里的路径就是类型声明的段名
    }

    [Fact]
    public void 段读取_无路径TryGet_段不存在返回false()
    {
        var config = LoadTOML("");
        Assert.False(config.TryGet<ExtraOptions>(out var extra));
        Assert.Null(extra);
    }

    // 故意声明空段名的类型：只在下面一条测试里用
    private sealed record EmptyNameOptions : Section
    {
        public override string SectionName => "";

        public string Name { get; init; } = "";
    }

    [Fact]
    public void 段读取_无路径重载_空段名门口拦下()
    {
        var config = LoadTOML("");
        // 段名按类型缓存，首次访问就把空段名拦下；外层是静态字段初始化的固定包装
        var e = Assert.Throws<TypeInitializationException>(() => config.Get<EmptyNameOptions>());
        var inner = Assert.IsType<ConfigException>(e.InnerException);
        Assert.Contains("EmptyNameOptions", inner.Message); // 错误要点名是哪个类型
    }

    [Fact]
    public void 装载_点路径存成嵌套表_不是平键()
    {
        // 存储形状的契约:树按段逐层嵌套,A.B.C 落成 A→B→C 三层,
        // 不存在 "A.B" 这样的合成键——Sections 能逐层走下去就是证明
        var config = LoadTOML("A.B.C = 1\nA.B.D = 2\nZ.X.Y = 3\nA.K = 4\n");

        Assert.Equal(new[] { "A", "Z" }, config.Sections().OrderBy(n => n).ToArray());
        Assert.Equal(new[] { "B" }, config.Sections("A")); // K 是标量,不算段
        Assert.Empty(config.Sections("A.B")); // B 下面全是标量,没有更深的段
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

    // ---- 变量展开与语法错误（合成内容，覆盖真实文件覆盖不到的分支）----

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
        // TOML 规范不许同一个键定义两次；直接读成表时 Tomlyn 只留后写的那个，语法校验这一关要拦下
        var file = WriteTemp("dup.toml", "[apps]\ngame = [\"a.dll\"]\ngame = [\"b.dll\"]\n");

        var e = Assert.Throws<ConfigException>(() => Config.Load(file));
        Assert.Contains("already defined", e.Message);
        Assert.Contains("dup.toml(3,1)", e.Message);
    }

    [Fact]
    public void 装载_同一层只差大小写的两个键_报错()
    {
        // TOML 里是两个合法的键，配置树按键查不分大小写会合成一个（后写的赢），装载时拦下
        var e = Assert.Throws<ConfigException>(() => LoadTOML("[apps]\ngame = [\"a.dll\"]\nGame = [\"b.dll\"]\n"));
        // 两种写法都报出来，改哪一个一眼看得到
        Assert.Contains("\"apps.Game\" differs only in case from \"apps.game\"", e.Message);
    }

    [Fact]
    public void 装载_不同层里大小写写法不同的键_照常装载()
    {
        // 只拦同一层：不同段里的同名键各住各的，互不相干
        var config = LoadTOML("[a]\nport = 1\n[b]\nPort = 2\n");
        Assert.Equal(1, config.Get<int>("a.port"));
        Assert.Equal(2, config.Get<int>("b.port"));
    }

    [Fact]
    public void 装载_一处错误连带多条_只报第一条加条数()
    {
        // 校验器遇到错误后还会接着往下报，报错只留第一条，后面的给个数
        var e = Assert.Throws<ConfigException>(() => LoadTOML("[node\nname = 1\n"));
        Assert.Matches(@"\(and \d+ more\)$", e.Message);
    }

    [Theory]
    // 嵌套超过解析器上限（64 层）：解析器直接抛 TomlException
    [InlineData("deep")]
    // 字符串里的反斜杠正好落在文件末尾：Tomlyn 的 bug，抛 ArgumentOutOfRangeException
    [InlineData("tail")]
    public void 装载_解析器自己抛的错_也包成ConfigException(string kind)
    {
        var toml = kind == "deep"
            ? "a = " + new string('[', 100) + new string(']', 100) + "\n"
            : "[node]\nname = 1\nbad line\npath = \"D:\\logs\\";
        Assert.Throws<ConfigException>(() => LoadTOML(toml));
    }

    [Theory]
    // 存成 GBK 的配置文件：中文字节不是合法 UTF-8，直接说清楚，不让替换字符流进解析器
    [InlineData(false)]
    // 同上，开头还带着 UTF-8 的 BOM：BOM 不能让严格解码失效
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
        // TOML 规范要求 UTF-8：存成 UTF-16（带 BOM）的不认，说清楚
        byte[] utf16 = [.. Encoding.Unicode.GetPreamble(), .. Encoding.Unicode.GetBytes("[node]\nname = 1\n")];
        using var stream = new MemoryStream(utf16);

        var e = Assert.Throws<ConfigException>(() => Config.Load(stream));
        Assert.Contains("not valid UTF-8", e.Message);
    }

    [Fact]
    public void 装载_带BOM的UTF8文件_照常装载()
    {
        // Windows 记事本等存出来的 UTF-8 常带 BOM：读的时候去掉，内容照常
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
        // 写线程跑的同时主线程持续读路径与整段，读写全程并发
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
