// server.csx —— server.toml 的脚本版对照：同一份节点配置，改用 C# 表达。
// 不参与构建；仓库既定设计仍是 node.toml（纯数据）+ bootstrap.csx（代码）按信任边界分工，
// 本文件只用来直观对比两种写法。
//
// 宿主契约（同 bootstrap.csx 约定）：无类、无方法；options 命名空间由宿主预导入，
// config（本节点配置树）由宿主注入。与 bootstrap 的「整个文件是一个表达式」不同，
// 配置脚本是若干条 Set 语句——值本身就是目的，没有要取回的编排对象。
//
// 与 TOML 版的三处客观差异（绑定结果一致）：
// - 数值以 int 落树（TOML 一律 long），绑定期无差别；
// - 枚举写成 NodeType.Game，落树为 "Game"（TOML 写 'game'，绑定期大小写不敏感）；
// - 类型化 Set 会把未赋值属性的默认值一并落树（如 datasource.main.datafile = ""），
//   TOML 只含显式写出的键。

// node info
config.Set(new NodeOptions
{
    Name = "game",         // 节点名
    Id = 1001,             // 节点业务ID
    Type = NodeType.Game,  // 节点类型
    Platform = "pc",       // 平台
    IsDev = true,          // 是否开发环境
    Admin = 9090,          // admin 端口
});

// main datasource
config.Set("datasource.main", new ConnectionOptions
{
    Host = "127.0.0.1:3306",    // host, IP:PORT
    Credential = "root:123456", // credential, username:password
    Database = "mysql:game",    // database, dialect:database
    Connections = 10,           // connections
    Diversion = ["agent*", "*"], // diversion rules
});

// minor datasource
config.Set("datasource.minor", new ConnectionOptions
{
    Database = "sqlite:minor", // database, dialect:database
    DataFile = "minor.db",     // datafile
});

// rpc
config.Set(new RpcOptions
{
    Hosts = { ["master"] = "0.0.0.0:10000", ["localhost"] = "0.0.0.0:10001" }, // hosts
    Ping = 5000, // ping interval
});
