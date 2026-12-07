# Aix.Conf 性能基准记录

基准数据是 tests/ 里的真实节点配置文件 server.toml；测法与跑法见
[Program.cs](Program.cs)（`dotnet run -c Release --project Aix.Conf/Aix.Conf.Benchmarks.csproj`）：
Stopwatch 括住整段循环除以次数，分配用 `GC.GetAllocatedBytesForCurrentThread` 前后差值除出。

## 本机硬件环境（2026-09-30 实测）

- CPU：12th Gen Intel Core i7-12700（12 物理核 / 20 逻辑核，混合架构 P/E 核）
- 内存：96 GB
- OS：Windows 10 企业版 LTSC（10.0.19044）
- SDK / Runtime：.NET SDK 10.0.400，.NET 10.0.11，X64

## 结果（两次运行取第一次，两次逐项偏差 < 3%）

| 操作          |    ns/op |  B/op |
|---------------|---------:|------:|
| Get 叶路径    |    71.53 |   160 |
| TryGet 未命中 |    49.35 |   144 |
| Get 段路径    |    33.17 |    32 |
| Bind 类型绑定 |  1466.35 |  1104 |
| Set 叶路径    |   239.97 |   672 |
| Set 段对象    |   414.38 |  1216 |
| Load 文件     | 92495.67 | 22538 |

校核：同日曾用 BenchmarkDotNet 0.15.8（ShortRunJob）测过一轮，量级一致，
分配逐项精确相同；其绝对耗时整体低 1.2~3 倍（基准子进程高优先级运行、
CPU 加速状态不同所致），不影响下面的量级结论。

## 解读

- **读端（Get/TryGet/段路径）几十纳秒**：写时复制下读路径就是裸字典逐段查找，无锁无拷贝。
  内存分配全部来自路径解析（`Split('.')` 切段），不是查找本身——每秒千万次读的量级，
  对位 XIS lcs 的 `get('a.b.c')` 在同一量级。
- **Bind 约 1.5µs / 1.1KB**：反射 + Activator 每次新建实例的固定成本。反复读取同一配置段时
  应在使用方缓存绑定结果，不要每帧 Bind。
- **Set 叶路径约 240ns / 672B**：写时复制的代价——克隆根段与写路径上的段、换根发布。
  配置是低频更新，这个成本完全无感；真到高频写的场景（XIS 里那是 lcs 管的业务数据），
  本来就该用别的载体。
- **Set 段对象约 414ns / 1.2KB**：在叶路径基础上多了对象分解与深一层的克隆合并。
- **Load 约 92µs / 22KB**：Tomlyn 解析 + 建树 + 变量插值，一次性启动成本，可忽略。
