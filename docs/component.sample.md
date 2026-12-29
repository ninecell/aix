# 组件与冷热分层样例（提案，未实现）

一套完整走一遍：两个组件（db 纯托管、navmesh 托管壳+原生芯）、三种节点（game/scene/login）、
从部署目录到 boot 日志。所有框架侧机制（IConfigurator / Configurator 参数 / Conf 桶 / 冷热分层装载）
都还没实现，本文是目标形状，供评估。

场景设定：

- **db 组件**：纯托管，业务函数库 + 连接池门面
- **navmesh 组件**：托管壳 P/Invoke 原生 C++ 寻路库，只有 scene 节点用
- login、game 节点不启动寻路服务，三个节点共用一套部署目录

---

## 1. 部署目录

```
basedir/
├── aix.exe, Aix.*.dll            # 通用宿主及其依赖
├── libs/                         # 框架、组件及其依赖
│   ├── Aix.Hosting.dll
│   ├── Aix.Db.dll
│   ├── MySqlConnector.dll        # db 的第三方依赖
│   ├── Aix.NavMesh.dll
│   └── navmesh-native.dll        # 原生库，扫描程序集时跳过
├── apps/                         # 热层：纯业务，可热更
│   ├── game/Game.dll
│   ├── scene/Scene.dll
│   └── login/Login.dll
├── conf/
│   ├── game.toml                 # 各节点配置（[node] 段）
│   ├── scene.toml
│   ├── login.toml
│   └── inc/                      # 组件配置文件：放哪、叫什么，业务说了算
│       ├── db.toml
│       ├── navmesh.toml
│       └── tlog.toml
└── data/
    └── scene1.nav                # 寻路网格数据（组件自己 Init 时读）
```

## 2. 入口和服务选择

- `aix` 扫描程序目录和当前工作目录，建立进程程序集集合。每个程序集只部署一份，目录名不决定节点类型。
- 按 `[node].type` 从集合元数据中选择唯一的 `[Orchestrator]`，在临时独立环境中执行一次。
- 编排完成后，按 `Kind` 查找启动服务、递归补全服务依赖并校验。内置服务和选中程序集中的其他服务可以动态创建。
- 命令树在进程启动时只建一次。业务管理命令只对编排入口和所选服务所在的程序集开放，同一程序集内不按方法隔离。例如，`scene` 节点可执行 `Scene.dll` 中的管理命令，不会自动开放 `Login.dll`、仅作为依赖的 `MySqlConnector.dll` 或独立命令库中的命令。

## 3. 节点配置

conf/scene.toml（mode 不写在这里，只从命令行来）：

```toml
[node]
name = "scene"
type = "scene"
id = 1
adminPort = 8181
```

conf/inc/db.toml（文件名、位置都是业务定的，组件只知道自己的段名）：

```toml
[db]
host = "10.0.0.5"
port = 3306
user = "game"
password = "secret"
database = "game"
```

conf/inc/navmesh.toml：

```toml
[navmesh]
mesh_file = "${basedir}/data/scene1.nav"
threads = 4
```

## 4. 组件怎么写

### 4.1 db（纯托管）

工程只依赖 Aix.Core（第三方依赖不限）；读取配置的 API 随 Core 下沉，组件不碰 Hosting。

Aix.Db/src/DbOptions.cs——数据形状：

```csharp
public sealed class DbOptions
{
    public string Host { get; set; } = "127.0.0.1";
    public int Port { get; set; } = 3306;
    public string User { get; set; } = "";
    public string Password { get; set; } = "";
    public string Database { get; set; } = "";
}
```

Aix.Db/src/DbConfigurator.cs——配置器：模板 + 装配：

```csharp
public sealed class DbConfigurator : IConfigurator
{
    // 起服时 [db] 段缺失，框架报错并打出这份模板
    public string Template => """
        [db]
        host = "127.0.0.1"
        port = 3306
        user = "root"
        password = ""
        database = "game"
        """;

    // 框架确认段在了才调这里：绑定 + 装门面
    public void Setup()
    {
        Db.Install(Configure.Get<DbOptions>("db"));
    }
}
```

Aix.Db/src/Db.cs——门面：业务直接调，不走邮箱（客户端自带线程安全，await 只停当前实体）：

```csharp
public static class Db
{
    private static DbPool? _pool;

    // 组件内装配，外部不可见
    internal static void Install(DbOptions options) => _pool = new DbPool(options);

    internal static void Shutdown() => _pool?.Dispose();

    public static Task<int> Execute(string sql)
    {
        // 未安装防呆：锚没被编排进来时，报错要能教人怎么修
        return (_pool ?? throw new Exception(
            "Db not installed: orchestration missing s.Add<DbComponent>()")).Execute(sql);
    }
}
```

（DbPool 是 MySqlConnector 连接池的封装，实现略。）

Aix.Db/src/DbComponent.cs——锚服务：

```csharp
[Service(Kind = "db", Amount = Amounts.Singleton, Configurator = typeof(DbConfigurator))]
public sealed class DbComponent : ServiceBase
{
    // 死：进程退出时把池关干净（Stop 钩子随 Init 握手落地）
    protected override Task Stop()
    {
        Db.Shutdown();
        return Task.CompletedTask;
    }
}
```

Aix.Db/Aix.Db.csproj：

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
  </PropertyGroup>
  <ItemGroup>
    <ProjectReference Include="..\Aix.Core\Aix.Core.csproj" />
    <PackageReference Include="MySqlConnector" Version="…" />
  </ItemGroup>
</Project>
```

### 4.2 navmesh（托管壳 + 原生芯）

与 db 同一套写法，差异两处：

- 门面内部用 LibraryImport 调原生库（实现略）；`navmesh-native.dll` 第一次被调用才进进程，
  装载层根本不碰它
- 锚的 Stop 释放原生句柄

```csharp
public sealed class NavMeshConfigurator : IConfigurator
{
    public string Template => """
        [navmesh]
        mesh_file = "${basedir}/data/scene1.nav"
        threads = 4
        """;

    public void Setup()
    {
        Nav.Install(Configure.Get<NavMeshOptions>("navmesh"));
    }
}

[Service(Kind = "navmesh", Amount = Amounts.Singleton, Configurator = typeof(NavMeshConfigurator))]
public sealed class NavMeshComponent : ServiceBase { }
```

## 5. 业务怎么写

Scene/src/Orchestrator.cs——scene 节点，全量：

```csharp
public static class Orchestrator
{
    [Orchestrator("scene")]
    public static void Scene(Orchestration o)
    {
        o
            // 配置桶：只报文件路径（纯数据），装载归 Booter，按书写顺序、后装盖先装
            .Config(c =>
            {
                c.Include("conf/inc/db.toml");
                c.Include("conf/inc/navmesh.toml");
            })
            .Services(s =>
            {
                // Add<T> 只记录服务的 Kind，不保留编排环境中的类型。
                s.Add<DbComponent>();
                s.Add<NavMeshComponent>();

                // 业务服务
                s.Add<AoiService>();
                s.Add<MoveService>();
            });
    }
}
```

game 节点——db 之外演示按模式做条件 include（对位 xis 的 `if server.ismode(...) then include ...`）：

```csharp
[Orchestrator("game")]
public static void Game(Orchestration o)
{
    o.Config(c =>
    {
        c.Include("conf/inc/db.toml");
        if (Node.Mode() == Modes.Run) c.Include("conf/inc/tlog.toml");
    });
    o.Services(s =>
    {
        s.Add<DbComponent>();
        s.Add<TlogComponent>();
        s.Add<PlayerService>();
    });
}
```

login 节点不包含寻路配置，也不添加或依赖 `NavMeshComponent`，因此不启动寻路服务。

业务工程（Scene.csproj）正常引用组件工程。发布 Scene 时输出目录会带出 `Aix.Db.dll` 等组件产物，
部署时只在 `libs/` 保留一份，不再复制到 `apps/`。

## 6. 启动过程（scene 节点，`aix server start --name=scene --mode=run`）

1. 读取 `conf/scene.toml`，按命令行设置 `node.mode`。
2. 根据 `type = "scene"` 选中 `Scene.dll` 的 `[Orchestrator("scene")]` 方法，在临时独立环境中执行后释放该环境。
3. 按编排顺序加载 `conf/inc/db.toml` 和 `conf/inc/navmesh.toml`。
4. 按 `Kind` 找出 `db`、`navmesh`、`aoi`、`move` 和递归依赖，校验后按累计权重排序。
5. 按序创建服务。在本提案中，`db` 和 `navmesh` 的配置器分别检查配置、初始化组件；缺段时打印模板并停止启动。
6. 等待停止信号；停服时由锚服务关闭连接池、释放原生句柄。

启动日志（示意）：

```
loading conf/scene.toml
orchestrator: Scene.dll (scene)
included conf/inc/db.toml → [db]
included conf/inc/navmesh.toml → [navmesh]

startup order:
  kind       weight  amount
  db         …       singleton
  navmesh    …       singleton
  aoi        …       pool
  move       …       pool

service up: db
service up: navmesh
service up: aoi
service up: move
scene(scene) up, mode run: 4 services
```

## 7. 换代的两种走法

- **改业务**（Scene.dll）：热层换血，冷层不动。Db、Nav 还是同一个 Type、同一个池，
  门面引用一根不断——这就是分层的全部意义
- **改组件**（Aix.Db.dll）：同样走热更，换版单位 = 它的上行依赖（引用它的组件与业务一起重装重绑）

## 8. 待定清单

- Configure 的读取面下沉 Core（组件只依赖 Core 的前提），名字沿用还是新起
- native dll 的探测路径：摆 basedir 根，或给冷层 ALC 挂 LoadUnmanagedDll 指到 libs/
- 锚的 Stop 依赖 Init 握手（Booter.cs:87 TODO）
- 可选配置组件（段缺不炸、用默认值）没有覆盖，需要时给 IConfigurator 加口子
