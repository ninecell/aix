# Aix.Demo

aix 的运行观察场：一个最小的"业务侧"，把整套框架从命令行入口跑起来，用来看运行时实际发生了什么、出了问题去哪里查。它不是发布包，也没有测试工程；随框架各环节落地，这里的可观察内容会越来越多。

## 结构

- `src/`：demo 服务与消息，以及编排器 `Orchestrator`（实现 IOrchestrator，报本节点的服务与配置清单）。编译出 Aix.Demo.dll，部署时整只放运行树的 `apps/`，由 manifest 声明、装载管线装进热更 ALC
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

`aix` 从可执行文件所在目录和当前工作目录发现命令。`BASEDIR` 只指定 `server` 读取配置和启动节点的根目录，不改变命令扫描范围。

排障：`AIX_DEBUG=1` 环境变量出完整堆栈；`./aix help` 看全部命令；日志按 `conf/demo.toml` 的 [logging] 段配置输出。

## 现在能看到什么

`server start --name=demo` 依次经过：banner → 命令扫描（在 libs/Aix.Hosting.dll 里发现 server 命令）→ 读 conf/demo.toml → 建日志工厂 → 按 manifest 装载 apps/Aix.Demo.dll（依赖分组、默认 ALC 一侧的门禁检查、组内路由）→ 扫 [Service] 登记 → 找到 `src/Orchestrator` 拿清单 → 按 [Service(Depends)] 展开依赖、按累计权重排出启动顺序 → 逐个起服务（日志里能看到 demo.Counter 排在依赖它的 demo.Agent 前面）。起完进程挂住，等停止信号：Ctrl+C 或 SIGTERM（Linux 上 systemd/kill 的常规停法），收到后冲完日志按 0 退出；`server stop` 走管理口喊停，还没做。消息分发（Runtime dispatch）落地前，服务只起不响。

`src/` 里的服务：

- **Agent**（demo.Agent）：[StateField] 字段状态 + echo 消息对，依赖 Counter；[Service(Conf)] 声明 [agent] 配置段，Init 时取用并打进日志
- **Counter**（demo.Counter）：StateStore 动态键计数

## 规矩

- Aix.Demo.dll 不被任何工程引用：一进引用链，它的名字就上了默认 ALC 一侧，manifest 再装它会被门禁拒掉（同 Aix.Hosting/tests/samples 的规矩）
- manifest.toml 由 deploy.sh 生成，不进版本库：条目写相对路径（按 manifest 文件所在目录补全），不展开变量
- 运行树整体在 `artifacts/demo/` 下，属构建产物，不入库
