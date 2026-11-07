# 监督者与异常处理

> 技术分析备忘，2026-11-07 整理。
>
> - 第一至四节描述上游 Proto.Actor（asynkron/protoactor-dotnet）的行为。结论来自读源码，关键结论用 Proto.Actor 1.8.0 官方包写小程序实测过；标了“按代码推演”的，是从代码推出来、没有实测的。
> - 第五节是给 Aix 的建议，尚未决定。
> - 第六节记录 2026-11-07 在 Aix 代码里发现、还没处理的问题。

## 一、actor 出异常之后

### 1. 邮箱接住异常

actor 每处理一条消息，都是邮箱的处理循环在调用它的 `ReceiveAsync`。这个循环外面有 try/catch：同步抛出的、`await` 之后才抛出的异常都会被接住。`Started`、`ReceiveTimeout`、`ReenterAfter` 的回调出错，也走同一条路。

两个例外：

- 处理 `Stopping` 时抛的异常只记一条日志，不再往下走，免得 actor 停到一半又被重启。
- `OutOfMemoryException` 直接结束整个进程。

### 2. 暂停邮箱，交出失败报告

- 给自己的邮箱发一条“暂停”：之后普通消息不再处理，排队的都保留；重启、停止这类系统消息照常处理。
- 写一份失败报告交给父级，里面有：出错的是谁（PID，Process ID，进程标识）、异常、这个 actor 的失败记录、出错时正在处理的那条消息。

出错的那条消息不会放回队列，就此丢掉，不会重试。如果它是一个请求，发请求的一方收不到任何回复。

### 3. 交给谁决定

每个 actor 身上有一个 `Parent` 字段（见第二节），报告交给谁由它决定：

- `Parent` 为空：在出错 actor 自己身上执行写死的默认策略。
- `Parent` 是守护者：守护者当场在出错 actor 的线程上执行配置的策略。
- `Parent` 是普通 actor：报告作为一条系统消息进父级的邮箱，排队等父级处理，按父级的策略决定。

### 4. 策略给出四种指令之一

| 指令 | 意思 |
|---|---|
| Resume | 继续：保留实例，跳过出错的这条消息 |
| Restart | 重启：换一个新实例 |
| Stop | 停掉 |
| Escalate | 交给上一级决定 |

重启次数上限的算法：

- 每个 actor 带一份失败记录（每次失败的时间），重启后保留。
- 只有决定 Restart 时才记一笔。统计窗口内的次数超过上限，就把这次 Restart 改成 Stop，并清空记录。
- 上限填 0：第一次决定重启就直接停。窗口不填：按终身次数算。
- Resume 和 Stop 不计数，所以 Resume 永远不会因为次数多被停掉。

默认策略：一律 Restart，10 秒内超过 10 次就停掉。

### 5. 四种指令分别会发生什么

| 指令 | 经过 |
|---|---|
| Resume | 取消暂停，接着处理下一条。同一个实例，字段全部保留 |
| Restart | 旧实例收到 `Restarting` → 停掉它的全部子 actor，等它们停完 → 旧实例实现了 `IDisposable` 就 Dispose → 用 Props 里的工厂造新实例 → 取消暂停 → 新实例收到 `Started` → 接着处理排队的消息 |
| Stop | 收到 `Stopping` → 停掉子 actor → 从进程表（登记所有 PID 的表）删除 → 收到 `Stopped` → Dispose → 通知监视它的 actor 和父级。排队的消息不再处理 |
| Escalate | 父级把这次失败当成自己的：父级也暂停，报告交给父级的上一级 |

Restart 之后：

- PID 不变，排队的消息不丢；字段回到初始值。
- 不发 `Stopping`、`Stopped`；监视它的 actor 收不到 `Terminated`。
- `ReceiveTimeout` 被取消；`Scheduler` 发的定时消息照样投给新实例；正在等的 `ReenterAfter` 回调被丢掉。
- 子 actor 不会自动重建，要新实例在 `Started` 里重新创建。

Escalate 之后：父级被重启或停掉时，会顺带停掉出错的子 actor；如果上一级对父级选了 Resume，出错的子 actor 没人管，会一直停在暂停状态（按代码推演）。守护者没有上一级，在守护者下返回 Escalate 会直接抛异常。

### 6. 失败记在哪里

业务消息出错时，Proto.Actor 不打 Error 级日志。它记录失败的地方只有三处：

- 内置的 OneForOne、AllForOne 策略执行时，打一条 Information 级日志：做了什么（Restarting、Stopping 等），对哪个 actor。
- 处理系统消息（`Started`、`ReenterAfter` 的回调等）出错时，打一条 Error 级日志。
- 打开 `ActorSystemConfig.WithDeveloperSupervisionLogging(true)` 后，每次失败连同异常打到控制台。

前两处写进 Proto.Actor 自己的日志工厂。不调用 `Log.SetLoggerFactory` 接上的话，这个工厂是空的，什么都不输出。

### 7. 被停掉之后，原来的 PID 发消息去了哪里

实测：actor 收到某条消息就抛异常，连续发 12 条，让它超过重启上限被停掉；然后分别用 `Spawn` 返回的 PID、以及同地址同编号新造的 PID 发消息，请求超时设 2 秒。

| 被停掉之后 | 没配守护者（默认策略） | 配了守护者（同样是 Restart、10 次/10 秒） |
|---|---|---|
| 用原 PID 发普通消息 | 消息消失，死信 0 条 | 进死信 |
| 用原 PID 发请求 | 等满 2 秒后 `TimeoutException` | 立刻 `DeadLetterException` |
| 用新造的 PID 发请求 | 立刻 `DeadLetterException` | 立刻 `DeadLetterException` |

死信指找不到接收方的消息，Proto.Actor 统一交给死信进程，发请求的一方会立刻收到失败。

没配守护者时出现“消息消失”的原因：

- 默认策略在出错 actor 自己身上执行。它停掉自己时，直接发一条停止系统消息，没有走 `Stop` 方法，进程对象没有被标记为“已死”。
- `Spawn` 返回的 PID 缓存着进程对象，只有对象被标记为已死，才会丢掉缓存、重新查进程表。
- 邮箱停在出错时的暂停状态，再也没人取消暂停。
- 结果：经原 PID 发来的消息塞进一个不会再处理的邮箱，不进死信，越积越多；请求只能等满超时。新造的 PID 没有缓存，查进程表查不到，就进了死信。

守护者停 actor 走的是正常的 `Root.Stop`，会标记已死，所以没有这个问题。父级 actor 用策略停掉子 actor，走的是和默认策略一样的路，有同样的问题。

## 二、父级与守护者

### 父级是什么

父级就是每个 actor 身上的 `Parent` 字段：创建时定好，之后不变，记着“我出错时把失败报告交给谁、我停掉时通知谁”。它有三种可能的值：

| `Parent` 里放的是 | 什么情况 | 出错时 |
|---|---|---|
| 空（null） | `Root.Spawn`，Props 上没配守护者策略 | 在自己身上走默认策略 |
| 守护者 | `Root.Spawn`，Props 上配了守护者策略 | 交给守护者，按配的策略决定 |
| 某个普通 actor | 在这个 actor 里用 `context.Spawn` 创建 | 交给这个 actor，按它的策略决定 |

谁是父级只看用哪个入口创建，跟是哪段代码、哪个 actor 发起的调用无关。比如 `ServiceManager` 在自己处理消息的代码里调 `Services.New` 起业务服务，而 `Services.New` 用的是 `Root.Spawn`，所以业务服务仍是顶层 actor，`ServiceManager` 不是它们的父级。`ServiceManager` 本身也是用 `Services.New` 起的，同样是顶层 actor。

实测，三种创建方式下读到的 `Parent`（策略 B 和 A 参数相同，是另一个对象）：

```
Root.Spawn,没配守护者策略       :自己 = $1   Parent = null
Root.Spawn,配策略 A             :自己 = $2   Parent = $guardian$3
Root.Spawn,也配策略 A           :自己 = $4   Parent = $guardian$3
Root.Spawn,配策略 B(另一个对象):自己 = $5   Parent = $guardian$6
在 actor $7 里用 context.Spawn:自己 = $9   Parent = $7
```

### 守护者是什么

守护者不是 actor：

- Proto.Actor 里凡是有 PID、能收消息的东西都继承 `Process`。actor 是其中一种（有邮箱，有 `ReceiveAsync`）；死信、事件流、等回复用的 future（一次性的收件进程）、远程节点的代理也都是。守护者的类型是 `GuardianProcess`，也是一种 `Process`，没有实现 `IActor`。
- 它在进程表里登记了一个 PID（名字形如 `$guardian$3`），好让 actor 能把它当父级。但它没有邮箱、没有处理循环、没有状态。
- 普通消息发给它会抛 `InvalidOperationException`。报错文字里自称 "Guardian actor"，只是随手的叫法。系统消息里它只认失败报告，收到就当场调用策略；其他的，比如它下面的 actor 停掉时发来的 `Terminated`，直接忽略。
- 每个策略对象对应一个守护者：第一次 `Root.Spawn` 用到某个策略对象时创建，之后用同一个策略对象的 actor 共用它；换一个策略对象，哪怕参数一样，就再建一个。
- 建了就不删，一直留到进程结束。
- 它不记自己管着哪些 actor（查子 actor 列表会抛异常），也没有上一级（上报会抛异常）。

`ActorSystemConfig` 里也有一处 `WithGuardianSupervisorStrategy(AlwaysRestart)`，那是给 Proto.Actor 自己的系统 actor（名字以 `$` 开头）用的，跟 `Root.Spawn` 起的普通 actor 无关。普通 actor 的全局默认配置原样返回，不加任何策略。

### 守护者策略写在谁身上、在哪执行

守护者策略写在新 actor 自己的 Props 上，但它配置的是“我出错时，我的上级用什么策略”。`Root.Spawn` 时读到它，找到或新建对应的守护者，设为新 actor 的父级。它和子 actor 策略方向相反：

| | 写在谁的 Props 上 | 管谁 |
|---|---|---|
| `WithChildSupervisorStrategy` | 父级 actor | 它以后创建的子 actor |
| `WithGuardianSupervisorStrategy` | 新 actor 自己 | 它自己 |

带守护者策略的 Props 只能配合 `Root.Spawn` 用；拿去 `context.Spawn` 会抛 `ArgumentException`。

做决定和执行决定不在同一个地方：

| 父级 | 策略代码在哪跑 | Restart、Resume、Stop 在哪执行 |
|---|---|---|
| 普通 actor | 父级的邮箱里，排队等它处理 | 出错 actor 自己的邮箱 |
| 守护者 | 出错 actor 的线程上，当场跑 | 出错 actor 自己的邮箱 |
| 空（默认策略） | 出错 actor 的线程上，当场跑 | 出错 actor 自己的邮箱 |

策略做完决定，只是给出错 actor 发一条 Restart、ResumeMailbox 或 Stop 系统消息。真正的重启、继续、停止，是出错 actor 在自己的邮箱里处理这条消息时完成的。

### 守护者当父级和普通 actor 当父级的区别

两者都收失败报告、按策略决定。普通 actor 当父级，还管着子 actor 的生死：它重启或停掉时，会先停掉全部子 actor；子 actor 停掉时，它会收到 `Terminated`。守护者这些都不管：不记自己管着谁，自己永远不停，`Terminated` 直接忽略。所以守护者是只处理出错、不管生死的父级。

## 三、自己写监督策略

Proto.Actor 里没有一个要专门写的“监督者 actor”。每个 actor 天然是它子 actor 的监督者，怎么处理由一个策略对象决定。策略实现 `ISupervisorStrategy`，只有一个方法：

```csharp
void HandleFailure(ISupervisor supervisor, PID child, RestartStatistics rs, Exception cause, object? message);
```

参数依次是：用来发指令的 `supervisor`、出错的 actor、它的失败记录、异常、出错时的消息。在方法里做判断，然后通过 `supervisor` 发出一个指令：`ResumeChildren`、`RestartChildren`、`StopChildren` 或 `EscalateFailure`。

想要 Erlang 那种专职的监督者，就写一个只负责创建子 actor 的 actor，用下面第 1 或第 2 个位置给它配策略。和 Erlang 的区别：Erlang 重启会产生新进程、新 PID，旧邮箱里的消息丢掉；Proto.Actor 重启后 PID 不变，排队的消息由新实例接着处理。

### 挂在哪

1. 父级 actor 的 Props 上 `.WithChildSupervisorStrategy(策略)`：管它创建的子 actor。策略在父级的邮箱里执行，和父级自己的消息排队，不用考虑并发。
2. 父级 actor 类自己实现 `ISupervisorStrategy`：优先于第 1 种，策略里能直接用父级的字段。上游代码在这里注释着还没写测试，用之前先自己测。
3. 顶层 actor 的 Props 上 `.WithGuardianSupervisorStrategy(策略)`：管 `Root.Spawn` 出来的这个 actor 自己。

### 写成什么

**① `OneForOneStrategy` 加判断函数**，最常用。判断函数只拿得到 PID 和异常：

```csharp
var strategy = new OneForOneStrategy(
    (pid, reason) => reason switch
    {
        TimeoutException          => SupervisorDirective.Resume,   // 状态没坏:跳过这条,接着处理
        InvalidOperationException => SupervisorDirective.Restart,  // 状态可能坏了:换新实例
        NotSupportedException     => SupervisorDirective.Stop,     // 重启也救不回来:停掉
        _                         => SupervisorDirective.Escalate, // 交给上一级(守护者下不能用)
    },
    maxNrOfRetries: 10,                       // 重启上限
    withinTimeSpan: TimeSpan.FromSeconds(10)  // 统计窗口
);
```

**② 内置的其他策略：**

- `AllForOneStrategy`：一个子 actor 出错，所有兄弟一起重启或停掉。只能挂在父级 actor 上；挂在守护者上，一走到重启或停止就抛异常。
- `ExponentialBackoffStrategy`：先等一段时间再重启，等待时间随失败次数变长，永不放弃，等待期间邮箱一直暂停。内部所有失败共用一个 `Random`（不是线程安全的），不适合当守护者策略。
- `AlwaysRestartStrategy`：总是重启，没有上限，也不打日志。

**③ 继承 `BaseSupervisorStrategy`：** OneForOne 和 AllForOne 都继承它。判断和计数的逻辑改不了（`HandleFailure` 不是 virtual），但可以重写 `LogAction`，把监督日志接到自己的日志系统。

**④ 自己实现 `ISupervisorStrategy`：** 需要出错的消息、失败记录时用，比如按次数升级处理、按消息类型区分、日志里带上消息类型。

```csharp
// 全局只建一份
sealed class ExampleStrategy : ISupervisorStrategy
{
    public static readonly ExampleStrategy Instance = new();

    public void HandleFailure(ISupervisor supervisor, PID child, RestartStatistics rs, Exception cause, object? message)
    {
        try
        {
            if (cause is not InvalidOperationException)
            {
                supervisor.ResumeChildren(child);   // 保留实例,跳过出错的这条消息
                return;
            }

            rs.Fail();                              // 记一次失败
            if (rs.NumberOfFailures(TimeSpan.FromSeconds(10)) > 10)
            {
                rs.Reset();
                supervisor.StopChildren(child);     // 10 秒内超过 10 次:停掉
                return;
            }

            supervisor.RestartChildren(cause, child);
        }
        catch
        {
            supervisor.ResumeChildren(child);       // 策略自己不能抛异常,也不能一个指令都不发
        }
    }
}
```

### 必须守的规矩

1. **每条路径最后都要发出一个指令。** 这时出错 actor 的邮箱已经暂停，什么都不发，它就一直停着，消息只进不出。
2. **策略代码不能抛异常。** 挂在父级 actor 上：父级自己算出错，再往上报。挂在守护者上或走默认策略：业务方法同步抛的异常，策略再抛会逃到线程池，整个进程崩溃；异步抛的，这个 actor 永久卡住（按代码推演）。所以策略里只放简单判断，要加日志就用 try/catch 包住，catch 里照样发一个指令。
3. **守护者下不能返回 Escalate，也不能用 `AllForOneStrategy`。** 两者一用就抛异常，结果同第 2 条。
4. **守护者策略对象全局只建一份。** new 几个就有几个守护者，而且永不删除。
5. **守护者策略要线程安全、要快。** 它在出错 actor 的线程上执行，多个 actor 同时出错就同时进来。不要有共享的可变字段（失败记录是每个 actor 自己的，随参数传入，可以放心用），也不要读写文件、访问网络或等待。
6. **策略管不到出错的那条消息。** 它已经丢了，发请求的一方收不到回复。给对方回错误、做补偿，要在处理消息的那一层做。
7. **重启的善后要自己做。** 重启只发 `Restarting`（给旧实例）和 `Started`（给新实例），不发 `Stopping`、`Stopped`。`Scheduler` 定时器、外部连接要在 `Restarting` 里清理。

### 一般怎么给异常分类

Erlang、Akka 这类框架通行的做法，是看出了这个异常之后，状态还可不可信：

- 状态没受影响（调别人超时、输入不合法）：Resume。
- 状态可能坏了：Restart，带上限。
- 重启也救不回来（配置错、缺资源）：Stop。
- 自己判断不了：Escalate，只在父子关系里能用。

配套的结构是：重要状态放在稳定的上层 actor，有风险的工作交给子 actor，子 actor 可以随便重启。

## 四、Resume 与请求：A 请求 B，B 出错时 A 会怎样

只配 Resume 时，A 会中断，但要等到超时，拿到的是超时错误，不是 B 的错误。Resume 只管 B 自己：B 丢掉出错的那条请求，接着处理下一条，没有谁给 A 回复，A 只能等到超时。要让 A 马上在请求那一行中断、并拿到 B 的错误，B 必须在处理消息的那一层接住异常、给 A 回一个错误。这件事监督策略做不到。

实测：A、B 都挂“出错就 Resume”的守护者策略，请求超时 2 秒。A 收到一条 work 后向 B 发请求，B 处理时抛异常；work 后面紧跟着一条 ping 发给 A。

| 场景 | A 在什么时候、以什么方式得知失败 | ping 什么时候被处理 |
|---|---|---|
| B 不接异常，A 用 `await` 等回复 | 2020 ms，`TimeoutException`，A 在请求那一行中断 | 2020 ms |
| B 接住异常并回一个错误，A 用 `await` 等回复 | 0 ms，A 在请求那一行抛出带 B 错误的异常 | 0 ms |
| B 不接异常，A 用回调（`ReenterAfter`）等回复 | 2017 ms，回调收到 `TimeoutException` | 1 ms |
| B 接住异常并回一个错误，A 用回调等回复 | 0 ms，回调收到 B 的错误 | 0 ms |

四种场景里，B 出错之后都能正常回复后面的请求。

从第一行还能看出：用 `await` 等回复时，A 在等待期间什么消息都不处理，系统消息也不处理；用回调等，A 照常处理别的消息。

## 五、Aix 的错误处理（建议，尚未决定）

### 目标：沿用 skynet 的语义

- A call B，B 出错：错误传给 A，A 当前这条消息在调用处中断，A 接着处理下一条消息。
- A send B，B 出错：只中断 B 当前这条消息，B 接着处理下一条，A 不受影响。
- B 重启还是继续，由业务判断。重启代价很大：状态全丢，高负载下还会引起连锁崩溃。

三者对照（Erlang 一栏来自对 OTP 的了解，未查源码核实）：

| | skynet | Erlang | Proto.Actor 默认 |
|---|---|---|---|
| A call B，B 出错 | A 立刻收到错误 | A 立刻收到异常 | A 收不到，等满超时 |
| A 不处理这个错误 | 只中断这条消息 | A 整个进程退出 | A 被重启 |
| A send B，B 出错 | A 不受影响 | A 不受影响 | A 不受影响 |
| B 自己 | 继续，状态保留 | 进程退出 | 重启，状态清空 |
| B 要不要重启 | 业务决定 | 看监督者配置 | 一律重启 |

### 各靠什么做到

下面的“派发层”，指 Runtime 收到消息后调用业务方法的那一层：`Runtime.ReceiveAsync`，以及 `Message.Call` 的回调。回调由 Proto.Actor 直接执行，不经过 `ReceiveAsync`，要单独包。“调用出口”指 `Message.Unwrap`，即把回复变成结果或异常的地方。

| skynet 里的行为 | Aix 里靠什么 |
|---|---|
| send：B 出错只中断 B 这条消息 | B 的派发层 catch：记日志，不往外抛 |
| call：B 出错，A 在调用处中断 | B 的派发层 catch 给 A 回 `Error`；A 的调用出口收到 `Error` 就抛异常 |
| A 中断后接着处理下一条 | A 的派发层 catch：记日志。A 这条消息也是别人请求来的，再给那个请求方回 `Error` |
| 重启还是继续由业务判断 | 默认继续；业务抛出约定好的“要求重启”异常才重启 |

调用出口把三种失败（对方回了 `Error`、超时、对方不存在）统一成 Aix 自己的一种异常再抛出，带上错误码和出错的服务；业务想降级时只接这一种（类型名待定）。错误沿调用链一层层往回传，每个服务自己都不受影响。

正常情况下，业务异常都在派发层被接住，到不了监督策略。监督策略只处理派发层漏掉的异常，比如框架自己的 bug。

### 监督策略放哪

创建服务 actor 用的 Props 在 `Aix.Core` 的 `Services.Spawn` 里造；`Aix.Hosting` 引用 `Aix.Core`，反过来不行。

- **A. 策略类放在 `Aix.Core` 内部，在 `Services.Spawn` 挂上。** Hosting 不用改，业务代码也看不到 Proto.Actor 的类型。推荐。
- **B. 策略类放在 `Aix.Hosting`，`Aix.Core` 开一个设置入口，启动时设进去。** 只有不同节点要用不同策略、或者要从配置里选策略时才值得。
- **C. 在 `Aix.Hosting` 做一个监督服务，让所有业务服务当它的子 actor。** 不推荐：它一重启，全部业务服务被停掉，而且不会自动重建；它在 `await` 时，出错服务的失败报告只能排队，比如它正等某个服务的 Init 回复，而那个服务恰好在 Init 里出错，两边会互相等到超时（按代码推演）；父级 actor 用策略停子 actor，还有第一节第 7 点的问题。

### 选什么策略

| 策略 | 说明 | 结论 |
|---|---|---|
| 一律 Resume | 和 skynet 一样，最简单 | 可以先用；缺点是业务没办法要求重启 |
| 默认 Resume，业务抛约定的“要求重启”异常才重启，带次数上限 | 对应“重启还是继续由业务判断” | 推荐 |
| 按异常类型分别决定 | 判断写死在框架里，业务没法按自己的情况定 | 不推荐 |
| 维持默认：一律重启，10 秒内超过 10 次停掉 | 一出错就清空状态；停掉后用原 PID 发消息没有下文 | 不推荐 |
| 一律停掉 | 一个 bug 就让服务没了 | 不推荐 |
| 内置的指数退避重启 | 本质还是重启，内部还有线程安全问题 | 不推荐 |

推荐的方案照第三节 ④ 的写法：重启条件换成“业务抛出约定的‘要求重启’异常”。派发层接住这种异常后，记日志、回错误，然后继续往外抛，交给守护者重启；其他异常记日志后 Resume。对其他异常，还可以顺手给等回复的一方回一个错误，免得它等到超时：

```csharp
if (MessageEnvelope.UnwrapSender(message) is { } sender)
    Services.System.Root.Send(sender, new Error { Code = "internal", Message = cause.Message });
```

挂上去只要在 `Services.Spawn` 造 Props 时加 `.WithGuardianSupervisorStrategy(策略实例)`。

### Init 出错是例外

“出错就继续”有一个例外：Init 出错。skynet 里服务的启动函数报错，`newservice` 直接失败，服务也会退出，因为没初始化好的服务，后面每条消息都可能出错。Aix 也应这样：Init 出错时不 Resume，由 Runtime 在执行 Init 时接住异常，告诉 `Services.New` 的调用方启动失败，然后停掉这个服务。这和 Init 握手是同一块，一起做。

### 业务代码的规矩

1. 不用给每个调用包 try/catch。想降级时才接，而且只接调用失败的那一种异常。
2. 预期内的失败（密码错、背包满）放在回复的字段里，不抛异常；异常只留给意外情况。
3. 先检查、后修改：可能失败的检查，包括调用别的服务，都放在第一次修改自己的状态之前，免得调用失败时留下改了一半的状态。
4. 不写 `async void`，也不写 `_ = XxxAsync()`：前者的异常绕过所有 catch，让整个进程崩溃；后者的异常被悄悄丢掉。

另外，用 `AsyncCall`（`await` 写法）等回复时，整个服务在等待期间停住，而 skynet 的 call 只挂起当前协程。调用可能很慢的服务时，用 `Call`（回调写法）。

## 六、Aix 代码现状（2026-11-07）

以下问题当天发现，尚未处理，怎么改由开发者决定：

1. `Runtime.ReceiveAsync` 的 catch 是空的。`Dispatch` 同步抛出的异常被静默吞掉，不记日志，也不回 `Error`。等 `Dispatch` 改成 async 方法后，这个 catch 一个异常都接不住：async 方法的异常装在返回的 Task 里，这里原样 return 出去，异常直接交给监督。建议改成 async 方法，在 try 里 await。
2. `Message.Call` 的回调把异常直接吞掉，没记日志，也没给原请求方回 `Error`，对方要等满超时。
3. `Message.Unwrap` 收到 `Error` 时，抛出的普通 `Exception` 只带了错误文字，错误码和出错的服务丢了。超时时抛 `TimeoutException`；对方不存在时抛 Proto.Actor 的 `DeadLetterException`，业务要接它就得引用 Proto.Actor。
4. Proto.Actor 的日志没接上（全仓没有调用 `Log.SetLoggerFactory`），服务被重启、被停掉都不留记录。
5. 服务没挂守护者策略，走默认策略：一次异常就清空状态；超过上限被停掉后，`Reference` 里缓存的 PID 发消息没有下文（第一节第 7 点）。
6. `ServiceManager.Start` 是 `void` 方法，里面却用了 `await`，编译会报 CS4033。直接加 `async` 变成 `async void`，会违反上面业务代码规矩第 4 条，而且邮箱不会等它跑完，后面的循环会和 `ServiceManager` 的其他消息同时执行。建议把 `ServiceBase.Start` 的返回值改成 `Task`（和 `Init`、`Stop` 一样），由 Runtime await。

## 依据

以下 Proto.Actor 路径相对上游仓库 asynkron/protoactor-dotnet 的根目录，行号为 2026-11 本地检出所见；Aix 路径相对本仓库根目录。

处理流程（第一节）：

- `src/Proto.Actor/Mailbox/DefaultMailbox.cs:181-248`、`:261-265`：处理循环接住同步、异步异常，交给 `EscalateFailure`；出错的消息不放回队列。
- `src/Proto.Actor/Context/ActorContext.cs:311-335`：暂停邮箱、写失败报告；`Parent` 为空走默认策略，否则发给父级。
- `src/Proto.Actor/Context/ActorContext.cs:337-363`：系统消息出错，记 Error 日志后同样上报。
- `src/Proto.Actor/Context/ActorContext.cs:736-762`：`Stopping` 里的异常只记日志。
- `src/Proto.Actor/Extensions.cs:55-64`：`OutOfMemoryException` 直接结束进程。
- `src/Proto.Actor/Supervision/Supervision.cs:17-18`：默认策略。
- `src/Proto.Actor/Supervision/BaseSupervisorStrategy.cs:45-105`：四种指令；只有 Restart 计数。
- `src/Proto.Actor/Supervision/RestartStatistics.cs:13-49`：失败记录。
- `src/Proto.Actor/Context/ActorContext.cs:652-670`、`:765-796`、`:818-825`：重启的经过。
- `src/Proto.Actor/Context/ActorContext.cs:799-816`：停止的经过。
- `src/Proto.Actor/Context/ActorContext.cs:562-576`：实例换了，就丢弃回调。
- `src/Proto.Actor/Context/ActorContext.cs:350`：取消暂停只作用于自己，不传给子 actor。
- `src/Proto.Actor/Logging/Log.cs:22`、`src/Proto.Actor/Supervision/OneForOneStrategyLogMessages.cs:9`、`src/Proto.Actor/Context/ActorContext.cs:315-321`：日志。
- `src/Proto.Actor/Context/ActorContext.cs:429`、`src/Proto.Actor/Process/ActorProcess.cs:35-38`、`src/Proto.Actor/PID.cs:53-73`、`src/Proto.Actor/Process/ProcessRegistry.cs:90`、`src/Proto.Actor/Context/RootContext.cs:126-135`：被停掉后原 PID 的去向。

父级与守护者（第二节）：

- `src/Proto.Actor/Context/IInfoContext.cs:16`、`src/Proto.Actor/Context/ActorContext.cs:39-48`：`Parent` 字段，创建时定好。
- `src/Proto.Actor/Context/RootContext.cs:85-89`：`Root.Spawn` 怎么定父级。
- `src/Proto.Actor/Context/ActorContext.cs:94-112`：`context.Spawn` 以自己为父级；带守护者策略时抛异常。
- `src/Proto.Actor/Context/ActorContext.cs:693-713`：父级 actor 处理子 actor 失败；actor 自己实现策略接口时优先。
- `src/Proto.Actor/Supervision/Guardians.cs:15-85`：守护者。
- `src/Proto.Actor/Process/Process.cs`：`Process` 基类。
- `src/Proto.Actor/ActorSystemConfig.cs:64`、`:73-81`、`src/Proto.Actor/Context/SystemContext.cs:24-47`：普通 actor 与系统 actor 的全局默认配置。
- `src/Proto.Actor/Props/Props.cs:208-215`：两个挂策略的入口。

自己写监督策略（第三节）：

- `src/Proto.Actor/Supervision/ISupervisorStrategy.cs`、`src/Proto.Actor/Supervision/ISupervisor.cs`、`src/Proto.Actor/Supervision/Supervision.cs:31`：策略接口、发指令的接口、判断函数。
- `src/Proto.Actor/Supervision/AllForOneStrategy.cs:42-43`、`src/Proto.Actor/Supervision/ExponentialBackoffStrategy.cs`、`src/Proto.Actor/Supervision/AlwaysRestartStrategy.cs:15-25`：内置策略。

Resume 与请求（第四节）：

- `src/Proto.Actor/Future/Futures.cs:106-116`、`src/Proto.Actor/Future/SharedFuture.cs:244-249`：等不到回复抛 `TimeoutException`。
- `src/Proto.Actor/Mailbox/DefaultMailbox.cs:181-248`、`:269-282`：消息没处理完，邮箱就停下等它，期间不会再被调度。
- `src/Proto.Actor/Messages/MessageEnvelope.cs:172`：从消息里取出等回复的一方。
- `src/Proto.Actor/ActorSystemConfig.cs:117`：默认请求超时 5 秒。

Aix（第五、六节）：

- `Aix.Core/src/Services.cs:54-66`：创建服务 actor，用的是 `Root.Spawn`。
- `Aix.Core/src/Aix.Core.csproj:29`、`Aix.Hosting/src/Aix.Hosting.csproj:22`：项目依赖方向。
- `Aix.Core/src/Runtime/Runtime.cs:42-56`、`Aix.Core/src/Runtime/Dispatch.cs:9-12`：派发入口。
- `Aix.Core/src/Messaging/Message.cs:15-25`、`:73-90`、`:93-102`：调用出口、`Call` 的回调、`AsyncCall`。
- `Aix.Core/src/Messaging/Response.cs`：`Error`。
- `Aix.Core/src/Service/ServiceBase.cs:41`、`Aix.Hosting/src/Builtin/ServiceManager.cs:40-48`、`Aix.Hosting/src/Booting/Booter.cs:58`：`Start` 的签名、`ServiceManager` 起服务、`ServiceManager` 自己被起。
