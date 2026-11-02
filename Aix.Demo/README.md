# Aix.Demo

aix 的运行观察场：一个最小的"业务侧"，把整套框架从命令行入口跑起来，用来看运行时实际发生了什么、出了问题去哪里查。它不是发布包，也没有测试工程；随框架各环节落地，这里的可观察内容会越来越多。

## 结构

- `src/`：demo 服务与消息。编译出 Aix.Demo.dll，部署时整只放运行树的 `apps/`，由 manifest 声明、装载管线装进热更 ALC
- `conf/demo.toml`：节点配置（[server] 与 [logging]）
- `deploy.sh`：把各工程产物组装成可运行目录 `artifacts/demo/`

## 跑起来

```bash
dotnet build Aix.slnx        # 产物在 artifacts/bin/<工程>/debug/
bash Aix.Demo/deploy.sh      # 组装运行树到 artifacts/demo/
cd artifacts/demo
./aix server start --name=demo   # 节点名 demo -> 默认读 conf/demo.toml
```

排障：`AIX_DEBUG=1` 环境变量出完整堆栈；`./aix help` 看全部命令；日志按 `conf/demo.toml` 的 [logging] 段配置输出。

## 现在能看到什么

`server start --name=demo` 依次经过：banner → 命令扫描（在 libs/Aix.Hosting.dll 里发现 server 命令）→ 读 conf/demo.toml → 建日志工厂 → 按 manifest 装载 apps/Aix.Demo.dll（依赖分组、默认 ALC 一侧的门禁检查、组内路由）。当前流程走到装载完成为止，之后的启动编排（服务注册、按依赖启动、常驻）落地时，demo 服务会跟着亮起来。

`src/` 里的服务就是给那一天准备的：

- **Agent**（demo.Agent）：[StateField] 字段状态 + echo 消息对，依赖 Counter
- **Counter**（demo.Counter）：StateStore 动态键计数

## 规矩

- Aix.Demo.dll 不被任何工程引用：一进引用链，它的名字就上了默认 ALC 一侧，manifest 再装它会被门禁拒掉（同 Aix.Hosting/tests/samples 的规矩）
- manifest.toml 由 deploy.sh 生成，不进版本库：装载管线目前要求绝对路径、不展开变量
- 运行树整体在 `artifacts/demo/` 下，属构建产物，不入库
