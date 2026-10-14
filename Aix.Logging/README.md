# Aix.Logging

aix 的日志库。全仓库统一用它写日志：拿 `ILogger` 用短名方法（`Info/Debug/Warn/Error/...`），输出由 Serilog 实现，按 `[logging]` 配置建出全进程共用的一个 `LogFactory`。

用法三步：**启动时建一次工厂 → 各处按名字拿 logger → 用短名写**。

## 1. 配置（node.toml 的 [logging] 段）

```toml
[logging]
console = true              # 输出到控制台；这行不写默认也是 true

[logging.level]
default = "information"     # 全局默认级别
"Game" = "debug"            # 只把 Game 开头的类别开到 debug
"Proto" = "warning"         # protoactor 内部日志只留 warning 以上

[logging.file]
path = "logs/game-.log"     # 不配 path 就不写文件
maxSizeMB = 100             # 单文件写满自动换新文件接着写
retainDays = 30             # 不配就永不删
```

什么都不配的默认行为：只输出到控制台、Information 及以上。

## 2. 启动（宿主代码，全进程一次）

```csharp
using Aix.Config;
using Aix.Logging;

Config config = Config.Load("node.toml");
using LogFactory factory = new(config.Bind<LoggingOptions>());   // Bind 按 [logging] 段填充
```

`using` 的意思是关服释放工厂时，会把队列里还没落盘的日志全部写完才退，不丢尾巴。

## 3. 写日志（业务/组件代码）

```csharp
using Aix.Logging;                          // 短名方法在这里
using Microsoft.Extensions.Logging;

public sealed class LobbyService
{
    private readonly ILogger _log;          // 拿一次存成字段，名字跟着组件走

    public LobbyService(ILoggerFactory factory)
        => _log = factory.CreateLogger("Game.Lobby");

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

消息里 `{PlayerId}` 是占位符，参数按顺序填。六个短名：`Trace / Debug / Info / Warn / Error / Fatal`，每个都有「只消息 / 消息+参数 / 异常+消息 / 异常+消息+参数」四个重载。

写出来的样子：

```
2026-10-13 20:15:03.482 +08:00 [INF] Game.Lobby: player 1001 entered
2026-10-13 20:15:04.101 +08:00 [ERR] Game.Lobby: enter failed, player 1001
System.InvalidOperationException: ...
   at LobbyService.Enter(...)
```

## 要点

- **logger 的名字就是调级别的钥匙**：配置里 `"Game" = "debug"` 按点号前缀作用到 `Game.Lobby`、`Game.Room.X`（最长的条目赢）；写成 `"none"` 就整类静音。名字跟组件/模块走，别乱起。
- **logger 拿一次存字段重复用**，不要每条日志现拿。
- **级别没开时不产生日志对象**，关着的级别一次调用就返回。
- **顺序和完整性不用管**：多条日志谁先调用谁先落盘，同一个 actor 写的顺序一定保持；队列满了调用会等而不是丢；唯一允许的丢失是文件写不进去（如磁盘满），恢复后会补一条说明。
- 第 1、2 步将来由 Aix.Hosting 包掉（建好工厂后交给 `Proto.Log.SetLoggerFactory`，让 protoactor 内部日志走同一条管道），业务代码永远只写第 3 步。
