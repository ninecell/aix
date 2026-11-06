# 组件与冷热分层样例（提案，未实现）

一套完整走一遍：两个组件（db 纯托管、navmesh 托管壳+原生芯）、三种节点（game/scene/login）、
从部署目录到 boot 日志。所有框架侧机制（IConfigurator / Configurator 参数 / Conf 桶 / 冷热分层装载）
都还没实现，本文是目标形状，供评估。

场景设定：

- **db 组件**：纯托管，业务函数库 + 连接池门面
- **navmesh 组件**：托管壳 P/Invoke 原生 C++ 寻路库，只有 scene 节点用
- login、game 节点不碰寻路——用来演示"登记全局一份，装载各节点算各自的子集"

---

## 1. 部署目录

```
basedir/
├── aix.exe, Aix.*.dll            # 框架（默认 ALC，冷）
├── manifest.toml                 # 部署清单
├── libs/                         # 冷层：组件与它们的第三方依赖
│   ├── Aix.Db.dll
│   ├── MySqlConnector.dll        # db 的第三方依赖，也是冷件，逐件登记
│   ├── Aix.NavMesh.dll
│   └── navmesh-native.dll        # 原生库：不是程序集，不进 manifest，只是文件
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

## 2. manifest.toml（部署清单）

```toml
# manifest.toml
# 一次部署里有哪些 dll：libs 是组件、库、第三方依赖，apps 是各节点类型的业务 dll
# 段名是框架定的，段里的键自己起；路径相对 basedir，写全，装载不搜索

[libs]
# LibLoader 装进单独的 libs ALC，装一次到进程退出，不热更，要改就是重新部署、重启进程
# 装哪些看引用：从本节点 apps 的引用算过去，引用到哪个装哪个，没引用到的不装
# 组只是写起来分堆，装载不按组；一个 dll 只能写一处

# 数据库（第三方依赖跟着组件一起登记）
db = [
    "libs/Aix.Db.dll",
    "libs/MySqlConnector.dll",
]

# 寻路（navmesh-native.dll 是原生文件不是程序集，不登记，放同目录）
pathfind = ["libs/Aix.NavMesh.dll"]

[apps]
# AppLoader 装进可卸载的 ALC，可热更；键是节点类型名，跟 [node] type 对上
# 游戏服
game = ["apps/game/Game.dll"]

# 场景服
scene = ["apps/scene/Scene.dll"]

# 登录服
login = ["apps/login/Login.dll"]
```

装载规则：

- **校验全量**：[libs] 全段与各节点清单的撞名、缺文件、冷层引用表里出现业务名，boot 期全查（PEReader 只读元数据）；一个 dll 冷热只能归一处：[libs] 组间重复、libs/apps 两段间重复都拒；[apps] 各节点清单之间的重复不算——业务公共 dll 跨节点共列是正常姿势，每进程只装一种节点类型
- **装载按子集**：组不参与计算，boot 时从本节点业务程序集的引用表出发算可达闭包，只装够得着的冷件。
  scene 算出三件，login 只算出两件，寻路一字节不进 login 进程
- 没被引用到的条目不会装，一份部署跑所有节点类型正好全用上

## 3. 节点配置

conf/scene.toml（mode 不写在这里，只从命令行来）：

```toml
[node]
name = "scene"
type = "scene"
manifest = "manifest.toml"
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
public sealed class Orchestrator : IOrchestrator
{
    public Orchestration Orchestrate()
    {
        return new Orchestration()
            // 配置桶：只报文件路径（纯数据），装载归 Booter，按书写顺序、后装盖先装
            .Conf(c =>
            {
                c.Include("conf/inc/db.toml");
                c.Include("conf/inc/navmesh.toml");
            })
            .Services(s =>
            {
                // Add<T> 的类型引用就是"本节点要用这个冷件"的声明，
                // boot 闭包据此把 Aix.Db / Aix.NavMesh 装进冷层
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
return new Orchestration()
    .Conf(c =>
    {
        c.Include("conf/inc/db.toml");
        if (Node.Mode() == Modes.Run)
        {
            c.Include("conf/inc/tlog.toml");
        }
    })
    .Services(s =>
    {
        s.Add<DbComponent>();
        s.Add<TlogComponent>();
        s.Add<PlayerService>();
    });
```

login 节点——最少引用：不写 navmesh 的 include、不 Add NavMeshComponent，
Scene 的业务代码里也没有任何 Nav 引用——三处一处不沾，寻路就不进这个进程。

业务工程（Scene.csproj）正常 ProjectReference 组件工程；发布 Scene 时输出目录会带出
Aix.Db.dll 等组件产物，部署脚本把它们挑出去——**冷层文件以 manifest 对账为准**。

## 6. boot 走一遍（scene 节点，`aix server start scene --mode=run`）

1. conf/scene.toml 装进 main 空间；mode 写进 node.mode
2. 读 manifest：[libs] 两组三件（db 两件、pathfind 一件）+ [apps] 本节点类型（scene）一件
3. 校验全量（PEReader，不装载）：撞名 / 缺文件 / 冷层引用表无业务名
4. 算可达闭包：Scene.dll 引 Aix.Db、Aix.NavMesh，MySqlConnector 由 Aix.Db 的引用带进 →
   冷层子集三件，LibLoader 建 libs ALC（不可收集）装上
   （login 节点同一份 manifest：Login.dll 只引 Aix.Db → 子集两件，pathfind 一件不装）
5. AppLoader 装业务热层；解析依赖时命中冷件名 → 直接返回冷层实例，不重装
6. Discover 扫三层（框架 + 冷层 + 业务），登记锚与业务服务
7. 调 Orchestrate() 拿清单；Booter 按序装载 Conf 桶里的文件进 main 空间 → [db]、[navmesh] 就位
8. 闭包展开 + 累计权重 → 启动顺序表
9. 逐个 New：
   - `db`：框架查 [db] 段在（在）→ `new DbConfigurator().Setup()` → 门面装好 → spawn 锚
   - `navmesh`：同上；缺段则报错并打出模板，节点起不来
   - 业务服务照旧
10. 挂住等停止信号；停时锚的 Stop 关池、放原生句柄

启动日志（节选）：

```
loading conf/scene.toml
manifest: libs 3, apps [Scene.dll]
libs closure: Aix.Db, Aix.NavMesh, MySqlConnector
loading libs: 3 assemblies (cold)
loading apps: Scene.dll (hot)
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
- **改组件**（Aix.Db.dll）：整套重发（libs/ 换文件、manifest 对账），重启进程。
  冷层改版=发版，热层改版=热更

## 8. 待定清单

- Configure 的读取面下沉 Core（组件只依赖 Core 的前提），名字沿用还是新起
- native dll 的探测路径：摆 basedir 根，或给冷层 ALC 挂 LoadUnmanagedDll 指到 libs/
- 锚的 Stop 依赖 Init 握手（Booter.cs:87 TODO）
- 可选配置组件（段缺不炸、用默认值）没有覆盖，需要时给 IConfigurator 加口子
- 冷件以裸串 kind 指向且零类型引用时，闭包算不进——boot 报错提示补引用，报错文案待写
