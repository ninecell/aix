# Aix.Demo

aix 的运行观察场：一个最小的"业务侧"，把整套框架从命令行入口跑起来，用来看运行时实际发生了什么、出了问题去哪里查。它不是发布包，也没有测试工程；随框架各环节落地，这里的可观察内容会越来越多。

## 结构

- `src/`：demo 服务与消息，以及编排入口 `[Orchestrator("demo")] public static void Demo(Orchestration o)`（由 `[node].type` 选择，框架创建并传入清单）。编译出 Aix.Demo.dll，部署时整只放运行树的 `apps/`，由 manifest 声明、装载管线装进热更 ALC
- `conf/demo.toml`：节点配置（[node] 与 [logging]）
- `conf/agent.toml`：Agent 的 [agent] 配置段，由编排器的配置桶（`Orchestrator` 里的 `.Config`）附给 Booter 装载，与 demo.toml 合并进同一配置空间
- `deploy.sh`：把各工程产物组装成可运行目录 `artifacts/demo/`

## 跑起来

```bash
dotnet build Aix.slnx        # 产物在 artifacts/bin/<工程>/debug/
bash Aix.Demo/deploy.sh      # 组装运行树到 artifacts/demo/
cd artifacts/demo
./aix server start --name=demo   # 节点名 demo -> 默认读 conf/demo.toml
```

`aix` 从可执行文件所在目录和当前工作目录发现命令。`BASEDIR` 指定 `server` 和 `admin` 读取节点配置的根目录，不改变命令扫描范围。

## 管理命令

另开一个终端，进入同一个 `artifacts/demo` 目录：

```powershell
.\aix admin list
.\aix admin --name=demo player list
.\aix admin --name=demo player list --limit=1
.\aix admin --name=demo player list --name="Chris Lee" --name=Bob
```

`admin list` 在本地列出部署目录里的管理命令，不要求节点在线。执行命令时，第一个 `--name=demo` 指定节点，后面的参数原样交给节点。`player list` 输出游戏进程的编号和示例玩家名，不是在线玩家数据。

业务类用 `[Command("player", Parent = typeof(Admin))]` 挂在 `Aix.Hosting.Commands.Admin` 下，动作方法用 `[Action]` 声明，见 `src/Commands/Player.cs`。方法在管理服务的邮箱里执行，可以直接处理，也可以向其它服务发消息。用 `WriteLine`、`WriteError` 输出，返回 `int` 或 `Task<int>` 作为退出码；直接写 `Console` 不会回传给客户端。

管理口只监听本机 `127.0.0.1`，仅用于可信本机环境。向 `conf/demo.toml` 中 `adminPort` 指定的端口发送 `POST /`，内容类型为 `application/json`，请求体例如 `{"args":["player","list","--limit=1"]}`，最多 64 KiB。节点只执行已加载程序集里的管理子命令。收到命令结果时 HTTP 状态为 200，按 `ExitCode` 判断执行结果，`Output` 和 `Error` 分别是标准输出和错误输出。等待回信超时不表示命令已撤销。

排障：`AIX_DEBUG=1` 环境变量出完整堆栈；`./aix help` 看全部命令；日志按 `conf/demo.toml` 的 [logging] 段配置输出。

## 现在能看到什么

`server start --name=demo` 依次经过：banner → 命令扫描（在 libs/Aix.Hosting.dll 里发现 server 命令）→ 读 conf/demo.toml → 建日志工厂 → 按 manifest 装载 apps/Aix.Demo.dll（依赖分组、默认 ALC 一侧的门禁检查、组内路由）→ 扫 [Service] 登记 → 找到 `src/Orchestrator` 拿清单 → 按 [Service(Depends)] 展开依赖、按累计权重排出启动顺序 → 逐个起服务（日志里能看到 demo.Counter 排在依赖它的 demo.Agent 前面）。起完进程挂住，等停止信号：Ctrl+C 或 SIGTERM（Linux 上 systemd/kill 的常规停法），停服成功后冲完日志按 0 退出，失败则继续运行，等待下一次停止信号重试；`server stop` 走管理口喊停，还没做。

`src/` 里的服务：

- **Agent**（demo.Agent）：[Stateful] 字段状态 + echo 消息对，依赖 Counter；[Service(Conf)] 声明 [agent] 配置段，Init 时取用并打进日志
- **Counter**（demo.Counter）：StateStore 动态键计数
- **BadStop**（demo.BadStop）：用 [Stateful] 标记停服失败次数和配置阈值。`conf/badstop.toml` 默认 `failTimes = 2`，前两次 Ctrl+C 故意让停服失败，第三次正常退出。

## 规矩

- Aix.Demo.dll 不被任何工程引用：一进引用链，它的名字就上了默认 ALC 一侧，manifest 再装它会被门禁拒掉（同 Aix.Hosting/tests/samples 的规矩）
- manifest.toml 由 deploy.sh 生成，不进版本库：条目写相对路径（按 manifest 文件所在目录补全），不展开变量
- 运行树整体在 `artifacts/demo/` 下，属构建产物，不入库
