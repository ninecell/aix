# Aix.Logging

aix 的日志库。全仓库统一用它写日志：拿 `ILogger` 用短名方法（`Debug/Info/Warn/Error`），只依赖 `Microsoft.Extensions.Logging.Abstractions`，不引入任何具体日志框架。

库本身出厂自带内置控制台输出（`Info` 及以上，支持 `template` 行格式，不写文件），没调 `LoggerFactory.Config` 时也能 `LoggerFactory.Create` 和写日志；`LoggerFactory.Config` 切换到正式管道后，之前已经缓存成字段的 `ILogger` 会自动切过去，无需重新获取。需要异步队列与滚动文件输出时，把外部实现的实例（服务端为 `Aix.Serilog` 包的 `SerilogProvider`）作为第二个参数传给 `LoggerFactory.Config`。

用法两步：**启动时 `LoggerFactory.Config` 建一次（要换输出实现就同时传入它的实例）→ 各处 `LoggerFactory.Create` 按名字拿 logger 用短名写**。

## 1. 配置（node.toml 的 [logging] 段）

```toml
[logging]
console = true              # 输出到控制台；这行不写默认也是 true

[logging.level]
default = "info"               # 全局默认级别
"Game" = "debug"               # Game 及其子类别（如 Game.Lobby）使用 debug，不匹配 GameServer
"Proto" = "warn"               # Proto 及其子类别只记录 warn 及以上级别的日志

[logging.file]
path = "logs/game-.log"     # 不配 path 就不写文件
maxSizeMB = 100             # 单文件写满自动换新文件接着写
retainDays = 30             # 不配就永不删
```

什么都不配的默认行为：只输出到控制台、Info 及以上。

## 2. 启动（全进程一次）

```csharp
using Aix.Core;
using Aix.Hosting;
using Aix.Hosting.Configs;
using Aix.Logging;
using Aix.Serilog;

Configure.TryGet<LoggerSection>(out var section);
var logging = section ?? LoggerSection.Default;    // [logging] 段没写就用全默认
LoggerFactory.Config(logging, new SerilogProvider(logging));   // 第二个参数是输出实现实例；不传就用内置控制台

// 运行时可通过 LoggerFactory.Create("Game.Lobby") 取得指定类别的记录器。

LoggerFactory.Dispose();   // 退出前等待队列中的日志处理完毕，释放 Serilog 输出并恢复默认控制台输出。
```

`LoggerSection`（Aix.Hosting）是 `[logging]` 段的实现，日志配置的默认值只有它一份（本库只消费配置，不为默认值负责；默认行格式原文定义在 `LoggerFactory.DefaultTemplate`，配置前后的输出格式连续）；Serilog 输出实现在 `Aix.Serilog`，启动时 `LoggerFactory.Config(logging, new SerilogProvider(logging))`，`aix server start` 已内置这一步。

不经过 `Aix.Hosting` 的进程：

- 只写控制台：直接调用 `LoggerFactory.Create` 就能输出（默认控制台、`Info` 及以上），也可以自己实现 `ILoggerOptions` 传给 `LoggerFactory.Config` 调整级别或行格式。内置控制台实现不支持写文件，配置了 `file.path` 会直接抛出 `NotSupportedException`。
- 要 Serilog 的控制台/文件输出：引用 `Aix.Serilog`，`LoggerFactory.Config(options, new SerilogProvider(options))`。
- 换自定义输出实现：实现 `ILoggerProvider`，把实例传给 `LoggerFactory.Config(options, provider)`。实例从此归 `LoggerFactory` 所有：`LoggerFactory.Config` 没接住（抛错）时当场释放，接住了随 `LoggerFactory.Dispose` 释放。

## 3. 写日志（业务/组件代码）

```csharp
using Aix.Logging;                          // 短名方法在这里
using ILogger = Microsoft.Extensions.Logging.ILogger;

public sealed class LobbyService
{
    private readonly ILogger _log = LoggerFactory.Create("Game.Lobby");   // 记录器可重复使用，调整日志级别后无需重新获取。

    public void Enter(long playerId)
    {
        _log.Info("player {PlayerId} entered", playerId);

        try
        {
            // ...业务...
        }
        catch (Exception e)
        {
            _log.Error(e, "enter failed, player {PlayerId}", playerId);   // 异常放第一个参数
        }
    }
}
```

消息里 `{PlayerId}` 是占位符，参数按顺序填，个数不限。四个短名：`Debug / Info / Warn / Error`，每个都有「消息+参数」和「异常在前、消息+参数」两种形状；比占位符多的参数会被丢弃。

消息模板就是这条日志的"身份"（和 xis 那边给格式串算 md5 当签名是一个用途）：

- 输出模板里配了 `{MessageTemplate}`，模板原文随行输出，从日志行直接看出这行是哪句模板写的；
- `LoggerFactory.TemplateStats()` 列出各模板从当前管道启用以来写了多少条（多的在前）——按量优化日志（删哪条、调哪个级别）时看它；级别没开被拦下的不计。

所以别把消息用 `$"..."` 拼好整句传进来——每条都成了独一份的"模板"，统计就废了；变化的部分写成占位符，值走参数。

写出来的样子：

```
2026.1214.2015.03482 [INF] Game.Lobby: player 1001 entered
2026.1214.2015.04101 [ERR] Game.Lobby: enter failed, player 1001
System.InvalidOperationException: ...
   at LobbyService.Enter(...)
```

## 要点

- **logger 的名字就是调级别的钥匙**：配置里 `"Game" = "debug"` 按点号前缀作用到 `Game.Lobby`、`Game.Room.X`（最长的条目赢，不分大小写）；写成 `"none"` 就整类静音。名字跟组件/模块走，别乱起。
- **logger 拿一次存字段重复用**，不要每条日志现拿。
- **级别没开时不产生日志对象**，关着的级别一次调用就返回。
- **顺序和完整性（服务端 Serilog 实现）**：`Aix.Serilog` 的 `SerilogProvider` 为控制台和文件各建一条队列加专用写入线程，谁先调用谁先落盘，队列满时等待而不丢；唯一允许的丢失是文件写不进去（如磁盘满），恢复后会补一条说明。没传输出实现时的内置控制台实现直接同步写到标准输出，不支持文件输出。
- 第 1、2 步已由 Aix.Hosting 包掉（`aix server start` 启动时配好、退出时 Dispose）；交给 `Proto.Log.SetLoggerFactory` 让 protoactor 内部日志走同一条管道的部分还待接，业务代码永远只写第 3 步。

## 配置参数一览

```toml
[logging]
console = true                  # 是否输出到控制台（标准输出）。true / false，默认 true，整行不写也是 true
#template = "..."               # 自定义每行格式，控制台和文件共用；不配（默认）用默认格式，写法见「时间戳与输出格式」。
                                # 自定义模板必须包含区分大小写的 {Message}，留空或全是空白会导致配置失败。

[logging.level]
default = "info"                # 没有匹配的类别规则时使用，默认为 info，不能设为 none。
"Game" = "debug"                # 类别名不区分大小写，按点号分段匹配，最长的匹配前缀优先。
"Game.Lobby" = "warn"           # 含点号的类别名要加引号。Game.Lobby 和它的子类别优先使用 warn。
"Noisy" = "none"                # 关闭 Noisy 类别的日志。

[logging.file]
path = "logs/game-.log"         # 文件路径，文件名里会插入日期；不配 path 就不写文件
maxSizeMB = 100                 # 每个文件达到此大小后换新文件，单位为兆字节，至少为 1。省略时只按天换文件。
retainDays = 30                 # 旧文件保留天数，至少 1；不配（默认）一个都不删
```

### 级别的取值

级别值写名字，不分大小写，从细到粗：

| 值 | 含义 |
|---|---|
| `trace` | 最细的跟踪信息 |
| `debug` | 调试信息 |
| `info` | 常规运行信息（默认级别） |
| `warn` | 可疑但不影响运行 |
| `error` | 出错，当前操作失败 |
| `fatal` | 致命，整个进程/节点要完 |
| `none` | 关闭。不能用于 default（等于全关，启动直接报错），用于单个类别=整类静音 |

类别的匹配规则：按 `.` 断开做前缀匹配，最长的一条生效，类别名不分大小写——`"Game" = "debug"` 作用到 `Game.Lobby`、`Game.Room.X`；同时配了 `"Game.Lobby"` 的，`Game.Lobby` 用自己那条。没配到的类别用 `default`。

### 文件的行为

路径写 `logs/game-.log`，实际文件是 `logs/game-20261014.log`（每天换一个）；同一天写满 `maxSizeMB` 后依次是 `logs/game-20261014_001.log`、`_002.log`……（不配 `maxSizeMB` 就不按大小换，一天只有一个文件）。进程重启后接着往当天最新的那个文件末尾追加，不清空。`retainDays` 按文件名里的日期算，每次换新文件时（包括启动时）删除超期的文件。

### 常见场景的配置

**本地开发——只看控制台，不写文件**，什么都不用配（默认就是）。

**按天换文件，不限大小，永不删**，只配 path 就是它（`maxSizeMB` 默认不按大小换）：

```toml
[logging.file]
path = "logs/game-.log"
```

**想把单日的量切成多个文件——配个大小上限**（写满 100 MB 换新文件接着写）：

```toml
[logging.file]
path = "logs/game-.log"
maxSizeMB = 100
```

**磁盘紧张——按大小切 + 只留 7 天**（管磁盘的是 `retainDays`）：

```toml
[logging.file]
path = "logs/game-.log"
maxSizeMB = 100
retainDays = 7
```

**生产节点——不开控制台、文件留 30 天、protoactor 内部只留 warn 以上**：

```toml
[logging]
console = false

[logging.level]
default = "info"
"Proto" = "warn"

[logging.file]
path = "logs/game-.log"
retainDays = 30
```

**排查问题——只给目标服务/实例开细级别**（配置常开用第一段，临时调某个实例用注释里的运行时调用）：

```toml
[logging.level]
default = "info"
"Game.Lobby" = "debug"      # Game.Lobby 及其子类别使用 debug。
```

```csharp
LoggerFactory.SetLevel("Game.Room.room-5", Level.Trace);   // 按完整类别名设置级别，不影响其他房间。
```

改每行长什么样（时间格式、字段增减）配 `template`，见「时间戳与输出格式」。

## 时间戳与输出格式

不配 `template` 时，每行日志用默认格式（原文定义在 `LoggerFactory.DefaultTemplate`，`LoggerSection.Template` 直接引用它）：

```
2026.1214.0930.05123 [INF] Game.Lobby: player 1001 entered
└年─.月日.时分.秒──┘ └级─┘ └──类别───┘ └──────消息───────┘
```

**日期和毫秒都已经有了**（时间格式 `yyyy.MMdd.HHmm.ssfff`：年.月日.时分.秒加三位小数，即毫秒）。要换格式就配 `template`，比如精确到微秒：

```toml
[logging]
template = "{Timestamp:yyyy.MMdd.HHmm.ssffffff} [{Level:u3}] {SourceContext}: {Message:l}{NewLine}{Exception}"
```

模板就是一段普通文本，`{字段名}` 会被替换成对应内容；字段可带对齐宽度（如 `{Level,-5:u3}` 左对齐、`{Level,5:u3}` 右对齐），`{{` 和 `}}` 转义为字面大括号。字段分两类：

| 字段 | 内容 | 说明 |
|---|---|---|
| `{Timestamp:格式}` | 时间 | 格式是 C# 日期格式串，大小写有别：`MM` 月、`mm` 分，`HH` 24 小时制、`hh` 12 小时制，`ff`/`fff` 两位/三位小数秒，`zzz` 带时区；默认是 `yyyy.MMdd.HHmm.ssfff` |
| `{Level:u3}` | 级别 | 支持 `u`/`w`/`t`（全大写/全小写/首字母大写）加宽度缩写，如 `u3` 出 `INF`、`ERR` |
| `{SourceContext}` | 类别名 | 即 `Create("Game.Lobby")` 传的名字 |
| `{Message:l}` | 消息 | `:l` 表示参数值不转义、按原文输出，写消息模板时一般都带上 |
| `{Exception}` | 异常堆栈 | 没有异常时为空，所以可以常驻模板 |
| `{NewLine}` | 换行 | 结尾要自己带，控制台和文件都**不会**自动换行，漏了整篇日志会挤成一行 |
| `{MessageTemplate}` | 模板原文 | 这条日志的消息模板（如 `actor {Id} entered`），即日志的"身份"——配了它，行内容和 `LoggerFactory.TemplateStats()` 的账能对上；每行会多推一次 scope，没这个需求别配。参数名别起成 `MessageTemplate`，会撞名 |
| 其他任何名字 | 这条日志的事件属性 | 来自消息模板里的参数名，如消息写 `"player {Id} entered"`，模板里就能用 `{Id}`；这条日志没有的属性渲染成空 |

内置控制台实现按上述同一套规则渲染模板，与 Serilog 的边界差异：`{Message}` 直接走 `Microsoft.Extensions.Logging` 的格式化器（字符串参数不加引号，也不解析 `@`/`$` 解构前缀），不支持业务经 `BeginScope` 挂入的额外属性，也不支持 Serilog 专有字段（`UtcTimestamp`、`Properties`、`TraceId`、`SpanId`），遇到时按缺失属性渲染为空且不补齐对齐空格。

两条规则，违反第一条启动时直接报错：

- 必须包含 `{Message}`（区分大小写；`{Message:l}`、`{Message,-20}` 这样带格式或对齐宽度的也算），否则消息内容会被静默丢掉；配了但留空或全是空白同样报错——要默认格式就把 `template` 这行从配置里删掉。
- 有异常时，堆栈跟在消息后面，位置由 `{Exception}` 决定，一般放在 `{NewLine}` 之后。

## 运行时调整级别

`LoggerFactory.Config` 从配置读取初始级别。之后可以在线调整，下一次写日志就生效，不用重启，也不用重新获取 logger：

```csharp
LoggerFactory.SetLevel(Level.Debug);                       // 全局默认
LoggerFactory.SetLevel("Game", Level.Debug);               // 适用于 Game 及其没有更具体规则的子类别。
LoggerFactory.SetLevel("Game.Room.room-5", Level.Trace);   // 不影响其他房间。
LoggerFactory.ClearLevel("Game.Room.room-5");              // 移除此项后重新匹配其余规则，本例中使用 Game 的运行时设置。
Level level = LoggerFactory.GetLevel("Game.Lobby");        // 查当前生效的级别
```

规则与 [logging.level] 完全同一套：按点号断开做前缀匹配，最长的条目赢（运行时条目和配置条目同台竞争），类别名不分大小写，都没有的用默认。所以**按实例调不需要单独的机制**——实例 logger 的名字里带上实例号（如 `Game.Room.room-5`），针对它加条目就是最长的那个，只影响它自己。

边界：

- 全局默认不能设成 `Level.None`（等于全关），传了直接抛错；要静音某一类，就对那个类别名设 None。
- 生效范围是本进程。要全集群调同一个服务，得由 Aix.Hosting 的管理命令广播到各节点（待建）。
- 重启后回到 node.toml，运行时的改动不持久化。
- 实例 logger 的自动创建与清理（服务实例激活时拿、钝化时还）由 Aix.Core 接入时补上；在那之前手动 `LoggerFactory.Create("Game.Room.room-5")` 就能用。

