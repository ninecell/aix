# AGENTS.md

面向 AI 编码代理（与人）的仓库协作准则。刻意保持精简：只写工具与 CI 无法自动强制的规则；机械格式问题由 `.editorconfig`、编译器与 analyzer 把关，不在此重复。

## 项目概要

- **loshu（洛书）**：ninecell 游戏服务端底层框架，基于 [ninecell/protoactor](https://github.com/ninecell/protoactor)（Proto.Actor fork）二次封装。
- .NET 10（`global.json` 锁定 SDK）；中心包管理（CPM）；版本由 MinVer 从 git tag 推导（形如 `1.0.100-loshu.1`）。
- 闭源私有仓库，包只发布到 `nuget.pkg.github.com/ninecell`，绝不发布 nuget.org。
- 面向人的介绍见 `README.md`；项目结构规划（讨论稿）见 `docs/structure.md`。

## 命令（验证闭环）

```bash
dotnet build Loshu.slnx        # 构建
dotnet test Loshu.slnx         # 测试（有测试项目后）
dotnet pack <项目> -o artifacts # 打包
```

- **任何代码改动完成后，必须构建通过（有对应测试则测试通过）才能报告完成**；失败就如实贴出输出。
- 新增包依赖：版本只登记在根 `Directory.Packages.props`；新增 `Proto.*` 引用前先读下节。

## 硬性边界（违反即错误）

1. **防腐层**：对外 API 一律不得暴露 `Proto.*` 类型，消费方只看得到 `Loshu.*` 抽象。
2. **fork 唯一来源**：`Proto.*` 只能经 `$(ProtoactorRoot)`（默认同级 `../protoactor/`）以 ProjectReference 引用 fork；`nuget.config` 的 packageSourceMapping 已物理禁止 nuget.org 官方包，任何试图绕过的改动都会失败。
3. 仓库级基线（TFM、nullable、包元数据、MinVer）在根 `Directory.Build.props`，不要在项目文件里重复。
4. 未经明确要求不 commit / 不 push；不主动引入新依赖与新公共 API，确需引入时先说明理由。
5. **源码结构**：每个包一个顶层目录，自含 `src/`（主工程）与 `tests/`（对应测试工程），
   如 `Loshu.Config/src/Loshu.Config.csproj` + `Loshu.Config/tests/Loshu.Config.Tests.csproj`；
   不设仓库级 src/、tests/ 平铺，跨包集成测试放顶层独立目录。
   `Loshu.slnx` 按包名建解决方案文件夹，注意 slnx 文件夹名必须以 `/` 开头结尾（如 `/Loshu.Config/`）。

## 代码规范

### 组织：单一职责

- 目录、模块、类、方法一律按单一职责组织：一个类只有一个变化的理由，一个方法只做一件事，一个目录只装一个主题。
- 出现以下信号即应拆分：类/文件超过 ~300 行、方法超过 ~40 行、参数超过 4 个、方法名里出现 And/Or。

### 注释

- 公共类（核心模块）：XML 文档注释说明职责与使用场景。
- 公共属性、方法参数、返回值：`<summary>` / `<param>` / `<returns>` 必填。
- 核心逻辑块：行内注释只解释**为什么**（约束、取舍、坑），不复述代码在做什么。
- 注释自洽：只说明每个成员自身的职责与用法，不引用 XIS 等旧框架做对照，不预设使用场景与角色（如「运维层」「宿主」「装服」），不标注典型调用方（如「xx 装配用」），不用内部行话（如 upsert）；迁移对照只写在 `docs/` 与 `xis.md`。

### 第一考量：性能与优雅

- 系统设计与代码编写中，性能与优雅始终是第一考量，先于功能堆叠与实现速度：
  - 热路径（每消息/每帧/每请求）避免多余堆分配与 LINQ 链；优先 `Span<T>`/`Memory<T>`、对象池、缓存。
  - 异步代码禁止同步阻塞（`.Result` / `.Wait()`）。
  - 优雅 = 用最少的抽象层次解决问题：命名准确表达意图，删除一切不承载语义的间接层与"以防万一"的参数。

### 不做临时兼容

- 禁止"临时兼容 / 先跑起来再说 / 以后再改"的方案：这类代码不会以后再改，只会沉淀为屎山。宁可现在停下来把问题讲清楚。
- 遇到兼容性冲突、两难设计、需要取舍的场合（性能 vs 可读性、保持兼容 vs 推倒重构、多个方案各有代价），**不要自行默默拍板**：抛出问题、列出各选项的代价，与开发者沟通确认后再动手。
- 发现存量代码有屎山倾向时，指出并提议重构，但不顺手大改（见「AI 行为准则」最小 diff）。

### C# 约定（工具未覆盖部分）

- PascalCase 类型与成员；camelCase 参数与局部变量；`_camelCase` 私有字段。
- 全局 nullable 已启用：集合不返回 null（返回空集合）；慎用 `!` 抑制符，使用时必须有注释佐证。
- 框架层输出全英文：`Loshu.*` 库代码的异常信息、日志内容一律用英文；中文只出现在注释与文档。

## AI 行为准则

- 改动前先读相关现有代码，沿用仓库既有模式；不擅自引入新范式。
- 以仓库真实代码为唯一事实来源，不凭训练记忆臆测 API 行为；拿不准就去读源码（含 fork 的 protoactor）。
- 最小 diff：只改与任务直接相关的代码；顺手重构、大范围格式化须先单独提出。
- 如实报告：测试失败、跳过的步骤、不确定的结论，都要明说，不粉饰。
- 本文件是活文档：仓库约定变化时同步更新；子模块长大后可在其目录加嵌套 AGENTS.md（就近优先）。
