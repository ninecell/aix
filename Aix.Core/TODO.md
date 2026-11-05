# Aix.Core TODO

## 把 protoactor 自己的日志接到 Aix.Logging(方案已验证,等排期)

现状:protoactor 用自己的静态入口 `Proto.Log` 拿 logger,默认是什么都不写的空工厂;全仓没有地方把我们的工厂交给它。
所以 actor 出错被重启(带异常堆栈)、创建 actor 失败、线程池卡顿超过 1 秒、ReenterAfter 回调被丢掉,这些日志现在全被丢掉。

做法(只改 Aix.Core,Aix.Logging 和 Aix.Hosting 不用动):

- 新增 internal 的 `ProtoLogs : ILoggerFactory`。交给 protoactor 的不是真正的 logger,而是一个转发者:
  每次写日志、每次问级别时,才去 `Logger.Create(name)` 取真正的 logger;取不到(Logger 还没 Config 或已经 Dispose)
  会抛 InvalidOperationException,接住后这条就不写。
  名字不带 `Proto.` 前缀的统一补上(ThreadPoolStats、SenderContextExtensions、SystemContext),
  配置里写一条 `"Proto"` 就能管住它的全部日志。
- `Services` 改成显式静态构造:先 `Proto.Log.SetLoggerFactory(new ProtoLogs())`,再 `new ActorSystem()`。
  顺序不能反:建 ActorSystem 时 protoactor 就建好了自己的几个 logger,晚了再接,它们就一直不写。

要注意:

- `Logger.Config` 要早于第一次用到 `Services`(Booter 构造时就是这样):建 ActorSystem 时打的启动信息、
  EventStream 只问一次的级别,都按那一刻 Logger 配没配好来定。
- actor 出错重启,protoactor 默认记成 Information(记 Error 的那条要开它的开发者开关才写),所以生产别把 `"Proto"` 配成 `warn`。
  接上之后顺手把 Aix.Logging/README.md 里推荐的 `"Proto" = "warn"` 改成 `info`。
  实测正常运行时 Info 级只有启动 3 行、关闭 2 行,收发消息一行不写;Debug 级每次回信一行,量大。
- 死信 protoactor 默认不记(DeadLetterThrottleCount 默认是 0),要看得改 ActorSystem 的配置。
- Logger 还没 Config 或已经 Dispose 时,protoactor 每问一次级别,转发者就抛接一次异常(约 1 微秒),只在启动前和退出后出现。
- 改成显式静态构造以后,调 `Services.Discover`、`CheckShape` 也会建出 ActorSystem;`Proto.Log` 的工厂是整个进程共用的,会被整个换掉。
- 业务代码同步抛的异常,现在被 Runtime.ReceiveAsync 里的空 catch 吞掉,到不了 protoactor,接上也看不到这部分(另一个问题)。
- 以后开 Remote/Cluster 会多出连接相关的日志,到时再量一次。

2026-11-03 记录,源自代码评审发现"Proto.Log 从没接上"。
