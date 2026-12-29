# Aix.Demo

aix 的运行观察场：一个最小的"业务侧"，把整套框架从命令行入口跑起来，用来看运行时实际发生了什么、出了问题去哪里查。它不是发布包，也没有测试工程；随框架各环节落地，这里的可观察内容会越来越多。

## 结构

- `src/`：示例服务、消息、管理命令和编排入口 `[Orchestrator("demo")] public static void Demo(Orchestration o)`，部署为 `apps/Aix.Demo.dll`
- `conf/demo.toml`：节点配置（[node] 与 [logging]）
- `conf/agent.toml` 和 `conf/badstop.toml`：由编排方法通过 `.Config` 指定，Booter 按顺序加载，与 `demo.toml` 合并进同一配置空间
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
.\aix admin --node=demo player list
.\aix admin --node=demo player list --limit=1
.\aix admin --node=demo player list --name="Chris Lee" --name=Bob
```

`admin list` 在本地列出发现的管理命令，不要求节点在线，也不代表每个节点都能执行这些命令。`--node=demo` 指定从 `conf/demo.toml` 读取管理端口，后面的参数原样交给节点。`player list` 输出游戏进程的编号和示例玩家名，不是在线玩家数据。

命令树在进程启动时只建一次。节点只开放编排入口和所选服务所在程序集中的业务管理命令，同一程序集内不按方法隔离。其他程序集、仅被引用的依赖库和独立命令库不会因为被扫描到就自动开放。`player list` 与编排入口都在 `Aix.Demo.dll`，所以 demo 节点可以执行它。

业务类用 `[Command("player", Parent = typeof(Admin))]` 挂在 `Aix.Hosting.Commands.Admin` 下，动作方法用 `[Action]` 声明，见 `src/Commands/Player.cs`。方法在管理服务的邮箱里执行，可以直接处理，也可以向其它服务发消息。用 `WriteLine`、`WriteError` 输出，返回 `int` 或 `Task<int>` 作为退出码；直接写 `Console` 不会回传给客户端。

管理口只监听本机 `127.0.0.1`，仅用于可信本机环境。向 `conf/demo.toml` 中 `adminPort` 指定的端口发送 `POST /`，内容类型为 `application/json`，请求体是字符串数组，例如 `["player","list","--limit=1"]`，最多 64 KiB。收到命令结果时 HTTP 状态为 200，按 `ExitCode` 判断执行结果，`Output` 和 `Error` 分别是标准输出和错误输出。等待回信超时不表示命令已撤销。

排障：`AIX_DEBUG=1` 环境变量出完整堆栈；`./aix help` 看全部命令；日志按 `conf/demo.toml` 的 [logging] 段配置输出。

## 现在能看到什么

`server start --name=demo` 读取 `conf/demo.toml`，按 `[node].type` 从进程程序集集合的元数据中找到唯一的 `[Orchestrator("demo")]`，在临时独立环境中调用一次。编排结束后释放环境，加载附加配置，再按 `Kind` 查找启动服务、递归补全服务依赖并校验。服务按累计权重依次启动，日志里能看到 `demo.Counter` 排在依赖它的 `demo.Agent` 前面。内置服务和选中程序集内的其他服务也可以按需动态创建。

节点启动后等待 Ctrl+C 或 SIGTERM。停服成功后写完日志，以退出码 0 结束；失败则继续运行，等待下次停止信号重试。`server stop` 尚未实现。

`src/` 里的服务：

- **Agent**（demo.Agent）：[Stateful] 字段状态 + echo 消息对，依赖 Counter；[Service(Conf)] 声明 [agent] 配置段，Init 时取用并打进日志
- **Counter**（demo.Counter）：StateStore 动态键计数
- **BadStop**（demo.BadStop）：用 [Stateful] 标记停服失败次数和配置阈值。`conf/badstop.toml` 默认 `failTimes = 2`，前两次 Ctrl+C 故意让停服失败，第三次正常退出。

## 规矩

- 宿主和自身依赖放在根目录，`Aix.Hosting.dll` 和其余框架依赖放在 `libs/`，`apps/` 只放 `Aix.Demo.dll`。每个程序集只部署一份，重复部署会导致扫描失败。
- 运行树整体在 `artifacts/demo/` 下，属构建产物，不入库
