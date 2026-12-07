# MemoryPack vs Protobuf vs Sproto：全 C# 双端协议格式实测

> 实测备查（2026-12-02 跑完，2026-12-03 整理）。
>
> - 问题：客户端、服务端都用 C# 时，协议格式用 MemoryPack（自己加 3 字节包头）、Protobuf 还是 skynet 的 Sproto——比网络流量、双端编解码效率、稳定性、版本兼容。
> - 实测结论：
>   - **速度 MemoryPack 最快。** 普通写法下六个形状的编解码全部第一，官方 Google.Protobuf 的耗时是 MP/Object 的 1.2~4.8 倍（Map 一组 23~44 倍）。
>   - **体积 Google.Protobuf 更小。** 只有 Move 一个形状 MemoryPack 小 1 字节（29 对 30），其余五个形状 Google.Protobuf 比 MP/Object 小 1.5%~37%，整数越密差得越多。
>   - **按位置写的 MemoryPack（默认写法、VersionTolerant 默认布局）在中间插字段会静默错位**：不报错，老字段读出垃圾。要在中间插字段必须开 VersionTolerant + 显式序号。
>   - **坏数据**：sproto-Csharp 按包里的长度先分配再读，一个 141 字节的坏包能换来 1.94 GB 分配；MemoryPack 对少数坏数据不抛异常直接返 null；Google.Protobuf、protobuf-net 无红旗，单次分配不超过 20 KB。
> - 官方立场（选型前必须知道）：**MemoryPack 的 README 现在写明它只面向可信数据，"不再推荐用于输入可能来自不可信方的场景，例如公网端点"**。客户端发到服务端的字节正属于这一类，原文见"稳定性"一节。
> - 状态：协议选型、参考实现回归怎么处理、Unity 客户端侧补测，三项都未拍板；本文只放数据和选项。
> - 数据来源：网上没有三家同机的现成对比，全部数字来自本目录 `src/` 的测试工程在 i7-12700（8P+4E）/ Windows 10 / .NET SDK 10.0.400 / Release 上跑出的 `results/`。

## 测试对象

| 代号 | 库 | 版本 | 说明 |
|---|---|---|---|
| MemoryPack/Object | Cysharp/MemoryPack | 1.22.0 | 默认模式：整数定长、无字段标签、按位置 |
| MemoryPack/VT | 同上 | 1.22.0 | `GenerateType.VersionTolerant` + `SerializeLayout.Sequential`，每个成员带长度前缀，仍按位置 |
| MemoryPack/VT+显式序号 | 同上 | 1.22.0 | VersionTolerant + `MemoryPackOrder`，按序号不按位置（只进兼容测试） |
| MemoryPack/struct-array | 同上 | 1.22.0 | 仅 Aoi：实体改成 unmanaged struct 数组，整块拷贝 |
| Google.Protobuf | Google.Protobuf | 3.36.2 | 官方运行时，protoc 生成代码（Grpc.Tools 2.86.0） |
| protobuf-net | protobuf-net | 3.4.51 | 第三方实现，特性标注，和官方同一种字节格式 |
| sproto | lvzixun/sproto-Csharp | 1291063（2020-08-03） | 第三方纯 C# 移植，原样编码 |
| sproto/packed | 同上 | | 编码后再做 sproto 的 0 压缩 |
| sproto/fixed-int（packed） | 同上 | | 坐标从 double 换成 ×1000 的整数；只进体积表和稳定性测试 |

六个消息形状，同一份固定随机种子的样本：

| 形状 | 内容 | 模拟场景 |
|---|---|---|
| Move | id + x/y/z/yaw + seq | 移动同步，小包高频 |
| Aoi | 40 个实体（id/type/x/y/z/hp） | 视野广播 |
| Chat | uid + 4 个汉字的名字 + 37 字符（93 字节）文本 + 时间 + 频道 | 带字符串 |
| Bag | 100 个道具（uid/cfgId/数量/等级/品质） | 大量小整数 |
| Rank | 50 条（名次/名字/分数/头像） | 整数 + 字符串混合 |
| Map | 1024 个 0~65535 的整数 | 纯整数数组 |

## 体积（字节，不含包头）

粗体 = 该形状最小。sproto/fixed-int packed 没进表：Move 31、Aoi 1257。

| 形状 | MP/Object | MP/VT | MP/struct-array | Google.Protobuf | protobuf-net | sproto | sproto/packed |
|---|---:|---:|---:|---:|---:|---:|---:|
| Move | **29** | 35 | — | 30 | 30 | 78 | 44 |
| Aoi | 1165 | 1408 | **1125** | 1147 | 1147 | 2696 | 1482 |
| Chat | 142 | 147 | — | **122** | **122** | 141 | 130 |
| Bag | 2505 | 3008 | — | 1886 | 1886 | 2936 | **1786** |
| Rank | 1621 | 1824 | — | **1016** | **1016** | 1674 | 1047 |
| Map | 4101 | 4104 | — | 2810 | 2810 | 4105 | **2556** |

MemoryPack/Object 对 Google.Protobuf，两种算法都列出来免得混淆：

| 形状 | MP 比 protobuf 大 | protobuf 比 MP 小 |
|---|---:|---:|
| Move | 小 1 字节 | — |
| Aoi | 1.6% | 1.5% |
| Chat | 16.4% | 14.1% |
| Bag | 32.8% | 24.7% |
| Rank | 59.5% | 37.3% |
| Map | 45.9% | 31.5% |

原因：MemoryPack 的整数是定长（int 永远 4 字节、long 永远 8 字节），protobuf 的 varint 把小整数压成 1~2 字节。整数越密、数值越小，差距越大——Bag、Rank、Map 正是这种形状。Aoi 主要是 double，protobuf 对 double 也是定长 8 字节，所以只差 1.5%。MP/VT 每个成员多一个长度前缀，六个形状全部比 Google.Protobuf 大（Move +5、Aoi +261、Bag +1122 字节）。

sproto 的字节数已和参考实现（cloudwu/sproto）逐字节交叉核对：8 个类型两边各自编码的结果完全相同，pack 结果也相同（`results/sp-xcheck.md`）。

## 速度（均值 ns；括号 = 相对 MP/Object 的倍数）

BenchmarkDotNet 0.15.8，InProcessEmit。普通写法（每次新缓冲 / 新对象）：

| 形状 编/解 | MP/Object | MP/VT | Google.Protobuf | protobuf-net | sproto | sproto/packed |
|---|---|---|---|---|---|---|
| Move | 18.1 / 26.8 | ×2.25 / ×1.66 | ×1.75 / ×2.45 | ×6.95 / ×8.03 | ×10.1 / ×3.6 | ×17.2 / ×7.9 |
| Aoi | 346 / 512 | ×1.92 / ×2.51 | ×3.46 / ×3.61 | ×18.9 / ×7.4 | ×32.7 / ×10.9 | ×49.9 / ×21.3 |
| Chat | 71.6 / 84.2 | ×1.16 / ×1.15 | ×1.20 / ×1.71 | ×2.50 / ×3.58 | ×4.9 / ×2.4 | ×9.3 / ×3.3 |
| Bag | 448 / 682 | ×2.19 / ×2.73 | ×4.80 / ×4.48 | ×19.6 / ×8.6 | ×19.0 / ×9.2 | ×29.0 / ×15.0 |
| Rank | 528 / 871 | ×1.76 / ×1.53 | ×2.69 / ×2.32 | ×7.73 / ×4.00 | ×9.2 / ×4.3 | ×14.4 / ×6.9 |
| Map | 178 / 193 | ×1.00 / ×1.03 | ×43.7 / ×22.8 | ×35.2 / ×33.4 | ×53.8 / ×16.4 | ×90.4 / ×44.9 |

- Aoi 的 MP/struct-array 比 Object 还快：×0.48 / ×0.33（体积也最小，1125 字节）。
- **Aoi 一行是机器上有游戏在跑时测的**：MP/Object 编码 346 ns，空载那次是 227 ns，慢 1.5 倍；只看括号里的倍数，别拿绝对值和别的形状比。其余五行空载。空载那次的完整数据在 `results/bench/SerBench.Bench.AoiBench-20261202-180541.log`。
- "protobuf" 是两个实现：官方 Google.Protobuf 的耗时是 MP/Object 的 1.2~4.8 倍（Map 一组 23~44 倍），第三方的 protobuf-net 是 2.5~19.6 倍（Map 一组 33~35 倍）。谈"protobuf 比 MP 慢多少"要按官方库算。
- MP/VT 的耗时是 Object 的 1.0~2.7 倍，除 Move 的编码（普通写法 40.7 对 31.6 ns、复用写法 25.8 对 15.5 ns）和 Chat 的复用编码（70.5 对 63.8 ns）外，仍比官方 Google.Protobuf 快。显式序号的写法没单独测速度；体积和按位置的 VT 相同（兼容测试里两者都是 35 字节）。
- 复用写法（`speed.md` 的 Reuse 两列）各家复用的东西不一样，只在同一个库内部比才有意义：MemoryPack 是真覆写（Move/Aoi/Bag/Map 的覆写解码 0 分配，带字符串的 Chat 128 B、Rank 1.74 KB 仍分配）；Google.Protobuf、protobuf-net 是先清空集合再合并，解码大多仍分配；sproto 只复用了 Stream 和对象壳。Move 这种小包上 Google.Protobuf 的复用编码（15.5 ns）比 MP/Object 的复用编码（19.6 ns）还快。

每次操作的分配量（编 / 解）：

| 形状 | MP/Object | MP/struct-array | Google.Protobuf | protobuf-net | sproto | sproto/packed |
|---|---|---|---|---|---|---|
| Move | 56 / 48 B | — | 120 / 224 B | 1.11 KB / 48 B | 288 / 280 B | 360 / 384 B |
| Aoi | 1.16 / 2.23 KB | 1.13 / 1.14 KB | 1.21 / 3.45 KB | 9.86 / 2.23 KB | 10.73 / 10.77 KB | 12.21 / 13.42 KB |
| Bag | 2.48 / 4.73 KB | — | 1.93 / 6.97 KB | 17.55 / 4.73 KB | 10.97 / 25.07 KB | 12.74 / 27.96 KB |

protobuf-net 的 Encode 分配含测试代码里 `ArrayBufferWriter` 自身的扩容，看库自己的分配量要看 `speed.md` 的 EncodeReuse 列。

## 稳定性

五个阶段：截断（样本的每个前缀长度）、随机翻 1 位、随机改 1 字节、整包随机垃圾、恶意长度前缀（int32 最大/最小值、2G varint 写到包内各个偏移）。中间三个阶段各 10000 个探针，恶意长度前缀阶段每个编解码器 77~1533 个；每个编解码器在独立子进程里跑。

41 个编解码器：**无崩溃、无卡死**（`results/fuzz/status.txt` 41 个 ok）。红旗（`results/fuzz/summary.md` 末尾）：

- **sproto-Csharp 的 `read_binary()` 先按包里的长度 `new byte[sz]` 再读，长度没有校验。** 带字符串字段的形状中招：Chat、Rank 的 sproto 和 sproto/packed 四个编解码器合计 2246 个探针单次分配超 1 MB，其余 sproto 编解码器 0 个。Chat:sproto 翻 1 位 207/10000 个探针超 1 MB，单次最大 1.00 GB / 758 ms；改 1 字节 198 个，最大 1.94 GB / 933 ms；整包垃圾 3 个，最大 1.54 GB；恶意长度前缀阶段 Chat:sproto、Rank:sproto 都抛了 `OutOfMemoryException`。Rank:sproto 翻位 441 个最大 1.83 GB / 1172 ms，改字节 430 个最大 1.98 GB；Rank:sproto/packed 改字节 331 个最大 1.99 GB。一个 141 字节的 Chat 包改一个字节，就能换来 1.94 GB 分配。
- **MemoryPack（Object / VT / struct-array）对坏数据大部分抛 `MemoryPackSerializationException`，但有一小部分不抛异常、直接返 null**：整包垃圾阶段每个编解码器 28~46/10000 个探针（0.3%~0.5%），恶意长度前缀 2 个，改字节阶段 Move/Object 也有 1 个。调用方必须判空，否则拿到的是空对象。
- **MemoryPack 官方 README 顶部的 `[!IMPORTANT]`**（2026-12-03 查）："MemoryPack is a high-performance serialization format for **trusted data only**: data produced and consumed by code you control, over channels you trust. With the recent rise in security issues found through AI-assisted vulnerability discovery, we no longer recommend using MemoryPack where the input can come from an untrusted party, such as public network endpoints or user-supplied files." 不可信输入官方推荐改用 MessagePack for C# v4；跨语言特性（含 TypeScript 代码生成）宣布将在下个版本移除。本次测的 1.22.0（2026-11-11 发布）更新说明里有一条 "Fix some security issues and stability for data types"（PR #477）；1.21.4 与 1.22.0 的攻击包对照见"客户端链路仍要用 MemoryPack 时的注意事项"一节。
- Google.Protobuf、protobuf-net：无红旗，各形状单次分配最大 4.9~19.7 KB。坏数据要么抛异常（`InvalidProtocolBufferException`、`ProtoException`、`EndOfStreamException` 等），要么解出不同内容，没有返 null 的。

## 版本兼容

给 Move 加一个字段，新旧类型互解对方的字节，只看六个老字段对不对（`results/compat.md`）：

| 格式 | 末尾追加：新字节→老类型 | 中间插入：老字节→新类型 | 中间插入：新字节→老类型 |
|---|---|---|---|
| MemoryPack/Object | 抛 MemoryPackSerializationException | **静默错位** | 抛异常 |
| MemoryPack/VT（按位置） | ok | **静默错位** | **静默错位** |
| MemoryPack/VT+显式序号 | ok | ok | ok |
| Google.Protobuf / protobuf-net / sproto | ok | ok | ok |

静默错位：不报错，老字段读出垃圾，进程照常跑。按位置的格式（MP/Object、MP/VT）字段顺序就是协议的一部分，中间插一个字段后面全部错位；按编号的格式（protobuf、sproto、MP 显式序号）在哪声明都一样。

## 维护状况（2026-12-03 查 GitHub 页面）

| 库 | 状态 |
|---|---|
| MemoryPack | 约 4.8k★，18 个 open issue；1.22.0 于 2026-11-11 发布 |
| Google.Protobuf | 官方运行时 |
| protobuf-net | 约 5k★，501 个 open issue |
| cloudwu/sproto（C/Lua 参考实现） | 985★，17 个 open issue，未归档、无停维声明；2023 年以来每年只有几次提交（最近三次 2024-07、2025-12、2026-08）；master 有一处回归，见下节 |
| lvzixun/sproto-Csharp | 最后提交 2020-08-03，无人维护 |

## 参考实现的一处回归（只影响 skynet 侧）

cloudwu/sproto 的 `e93fd5a`（2026-08-15，PR #123）把 `todword()` 的返回类型从 `uint32_t` 改成 `size_t`，而函数体 `p[0] | p[1]<<8 | p[2]<<16 | p[3]<<24` 是有符号 int，最高字节 ≥ 0x80 的 dword 从此被符号扩展成 `0xFFFFFFFF........`。64 位解码路径 `low | hi<<32` 的高 32 位因此全被置 1：**低 32 位最高位为 1 的 double / 64 位整数被解成垃圾（double 表现为 NaN），参考实现自己编的字节自己都解不回来**，随机坐标约一半中招。上一提交 `5b63245`（2025-12-29）正常。上游无人报。

复现：`src/tools/build-sproto-xcheck-deps.cmd` 把 `SPROTO_COMMIT` 改成 `e93fd5a`，重编、重跑 `sp-xcheck`，Move/Aoi 两行会变成 bytes identical = no、C# reads reference bytes = MISMATCH。

C# 对 C# 双方都用 sproto-Csharp，不受影响。skynet 侧的处理有三种选择，待拍板：sproto 钉在 ≤5b63245；协议里的 double 改成定点整数；向上游报 issue。

## 流量与 CPU 估算

假设每个客户端 Move 15 包/秒上行 + Aoi 10 包/秒下行，只算载荷（3 字节包头 + TCP/IP 每包约 60 字节对所有格式一样，不进比较）：

| 格式 | 每客户端 B/s | 1000 客户端 | 相对 Google.Protobuf |
|---|---:|---:|---:|
| MP/struct-array | 11,685 | 11.7 MB/s（93 Mbps） | −2.0% |
| Google.Protobuf | 11,920 | 11.9 MB/s（95 Mbps） | — |
| MP/Object | 12,085 | 12.1 MB/s（97 Mbps） | +1.4% |
| sproto/fixed-int packed | 13,035 | 13.0 MB/s（104 Mbps） | +1.0% |
| MP/VT | 14,605 | 14.6 MB/s（117 Mbps） | +22.5% |
| sproto/packed | 15,480 | 15.5 MB/s（124 Mbps） | +29.9% |
| sproto 原样 | 28,130 | 28.1 MB/s（225 Mbps） | +136% |

高频路径上 MP/Object 和 Google.Protobuf 几乎一样大（Move 持平、Aoi 差 1.5%）；差距在 Bag、Rank、Map 这类大包上，这些包省不省流量取决于发送频率（打开背包才发一次的话，省 25% 没有实际意义）。Move 这种 29 字节的包，每包固定开销（约 60 字节）比格式之间的载荷差（1 字节）大 60 倍——**小包的格式差没有意义，减少包数或合包才省流量**。

CPU（单核占比，普通写法）：每秒 1.5 万次 Move 解码 ≈ MP/Object 0.04%、Google.Protobuf 0.10%、sproto 0.14%、protobuf-net 0.32%；每秒 1 万次 Aoi 编码 ≈ MP/Object 0.23~0.35%、MP/struct-array 0.08~0.16%、Google.Protobuf 0.93~1.2%、protobuf-net 4.1~6.5%、sproto 7.5~11.3%、sproto/packed 11.6~17.3%（区间两端 = 空载那次 / 有游戏在跑那次，都是实测值）。垃圾量：每秒 1 万次 Aoi 编码，sproto 约 107 MB/s，MP/Object 约 11.6 MB/s。

## 怎么解读

实测是 MemoryPack 快、Google.Protobuf 小；再叠加 MemoryPack 官方"只面向可信数据"的立场，取舍按链路分：

- **公网客户端 ↔ 服务端（字节来自不可信方）**：按 MemoryPack 官方立场，这条链路不在它的推荐范围内。稳妥的选择是 **Google.Protobuf**：五个形状更小、按编号兼容、坏数据只抛异常不返 null、官方运行时。代价是耗时是 MP/Object 的 1.2~4.8 倍（Map 一组 23~44 倍），要写 .proto。
- **明知官方立场仍要用 MemoryPack 的速度**：防护只能自己做——网关先按包长限幅再解码（不得把客户端字节直接喂给 MemoryPack）、解码结果判空、异常按断线处理——并且钉在含安全修复的版本上。这是工程缓解，不是官方认可；绝对 CPU 差距见上一节（每秒 1 万次 Aoi 编码，MP/Object 占单核 0.23~0.35% 对 Google.Protobuf 0.93~1.2%），值不值得由选型决定。逐条展开与攻击包实测见下一节。
- **MP/VT + 显式序号**：中间插字段也兼容，同样受官方立场约束；体积在 MP/protobuf 三家里六个形状全部最大（比 Google.Protobuf 大 17%~80%）。速度实测的是按位置的 VT（比 Google.Protobuf 快，例外见"速度"一节），显式序号写法没单独测。
- **服务端之间、内部链路（字节可信）**：MP/Object 没有上面的顾虑，是最快的选择；代价只是 Bag/Rank/Map 这类大包比 Google.Protobuf 大 33%~60%。
- **sproto-Csharp 不建议**：无维护、慢（编码耗时是 Google.Protobuf 的 1.2~9.5 倍，编码分配量是它的 2.4~8.9 倍）、坏包分配失控、原样编码体积大（是 Google.Protobuf 的 1.16~2.60 倍）。它唯一占优的是整数密集的大包 packed 后最小（Bag 1786 对 1886、Map 2556 对 2810 字节），但 Google.Protobuf 只大 6%~10%，而这两个形状上 packed 的编码耗时是它的 2.1~6.0 倍。

## 客户端链路仍要用 MemoryPack 时的注意事项

"怎么解读"第二条的展开。先说清楚针对的是什么：MemoryPack 读取器的前提是"字节一定是它自己写的"，为了快直接按内存地址读，畸形字节在它这里的后果分五类——① 读取位置跑出缓冲区（越界读、崩进程）；② 按伪造的长度分配内存（拒绝服务）；③ 解出来的非法值原样交给业务（可能崩进程）；④ 出错不一定抛异常，可能给 null 或错的值；⑤ 修复不发安全公告。① 只能靠库自己修，业务侧拦不住；②④ 业务侧只能减轻、挡不全；③ 靠业务校验，校验多少挡多少。

能做的七条：

1. **固定 ≥ 1.22.0，并盯新版本**（对应 ①②⑤）。
2. **解码前在包头按消息类型限长**（对应 ②）。它管得住随包大小放大的分配；Brotli 字段和自引用类型这两种放大不随包大小走，限长管不住。
3. **解码结果判 null；解码抛出的任何异常一律按断线处理**，不能只接 `MemoryPackSerializationException`（对应 ④）。这条的前提是包已经按长度包头切好——切包时凑不齐的半包要继续等字节，不算坏包。
4. **业务侧校验范围：枚举、数量、索引、时间；字符串还要查内容和控制字符**（对应 ③）。
5. **契约里避开出过事的类型**（对应 ①②③）：多维数组、`BitArray`、`DateTimeOffset`；Brotli 字符串和字节数组要么不用，要么给字段配一个贴合实际大小的解压上限（默认上限 128 MiB，13 字节的包就能让服务端先分配约 134 MB 再报错；上限在分配之前检查，配小了就管用）。
6. **契约里不能有自己引用自己的类型**（树、回复链、文件夹这类）。MemoryPack 没有嵌套深度上限，1.22.0 也没有。
7. **契约里不能有 `System.Type` 成员**。只有这种成员会在字节里带类型名，解包时按名字解析类型，名字由发送方决定。

实测依据（2026-12-03。手造字节直接喂给 `MemoryPackSerializer.Deserialize`，每个探针一个独立子进程、进程堆上限 512 MB；"分配"是解码期间的分配量，含约 30 KB 的一次性初始化；KB / MB 按十进制算）。

伪造长度和数量，两个版本各跑一遍：

| 手造的包 | 字节数 | 1.22.0 | 1.21.4 |
|---|---:|---|---|
| 字符串长度写 int.MinValue（声称 2 GB 的 UTF-8），utf16 提示写 0 | 42 | 抛 MemoryPackSerializationException | **进程退出，访问违例 0xC0000005** |
| 同上，utf16 提示写 1 | 42 | 抛 MemoryPackSerializationException | 抛 MemoryPackSerializationException |
| 字符串长度写 0x3FFFFFFF（声称 10 亿字符） | 42 | 抛 MemoryPackSerializationException | 抛 MemoryPackSerializationException |
| 集合数量写 int.MaxValue、0x20000000、0x7FFFFFF0（`List<int>`、`double[]`、`string[]`、`byte[]` 各挑一种组合） | 42~51 | 抛 MemoryPackSerializationException | 抛 MemoryPackSerializationException |
| 集合数量写 −2（`List<int>` / `string[]`） | 42 / 51 | 抛 ArgumentOutOfRangeException / OverflowException | 同左 |
| 字符串声称 2 字节、实际只给 1 字节（后面的字段整体错 1 位） | 42 | 抛 MemoryPackSerializationException | 抛 MemoryPackSerializationException |
| 二维数组：元素数写 2，维度写 5000 × 5000 | 51 | 抛 MemoryPackSerializationException，分配 30 KB | 抛 MemoryPackSerializationException，**先分配 100 MB** |
| VersionTolerant 多出来的成员长度写 −1000000 | 104 | 抛 MemoryPackSerializationException | **进程退出，访问违例 0xC0000005** |
| Brotli 字符串长度写 0x40000000（乘 2 溢出） | 13 | 抛 OverflowException | 抛 OutOfMemoryException（试图分配 2 GB 字符串） |

1.22.0 上仍在、1.21.4 结局相同的（不重复列）：

| 手造的包 | 字节数 | 结局（两个版本相同） |
|---|---:|---|
| Brotli 字符串声称 6400 万字符；Brotli 字节数组声称 128 MiB | 13 / 17 | 抛 MemoryPackSerializationException，**先分配约 134 MB**（等于默认解压上限 128 MiB = 134,217,728 字节）；长度再大 1 的包只分配 32 KB 就抛 |
| UTF-8 字符串：10 万个 'A'，utf16 提示写（剩余字节 + 1）× 3 | 100,041 | 解出 300,063 字符（多出的 20 万个是 `\0`），分配 641,328 字节，是包大小的 6.4 倍 |
| UTF-8 字符串：1 个 'A'，utf16 提示写 60 | 42 | 解出 "A" 后面跟 59 个 `\0` |
| 对象数组 10 万个 null | 100,017 | 解出，分配 828,640 字节，是包大小的 8.3 倍 |
| 枚举写 999999、double 写 NaN、数量写 −5 | 17 | 原样解出，不校验 |
| 非法 UTF-8，utf16 提示写 0 / 写 2 | 45 | 解出（非法字节换成 U+FFFD）/ 抛 MemoryPackSerializationException |
| 字符串中间带 `\0` | 49 | 原样解出 |
| Union 标签写 7（没登记过） | 2 | 抛 MemoryPackSerializationException（"not found in Animal MemoryPackUnion annotations"） |
| `System.Type` 成员写 "System.String, System.Private.CoreLib" | 46 | 解出 `System.String` 的类型对象 |

自引用类型（`Node { int Id; List<Node>? Children }`）的嵌套深度，对照 Google.Protobuf 3.36.2 的同类消息：

| 嵌套层数 | MemoryPack 1.22.0 | MemoryPack 1.21.4 | Google.Protobuf 3.36.2 |
|---|---|---|---|
| 101 | 解出 | 解出 | 解出 |
| 102 | 解出 | 解出 | 抛 InvalidProtocolBufferException |
| 2700（24 KB） | **进程退出，栈溢出 0xC00000FD** | 解出 | 抛 InvalidProtocolBufferException |
| 2900 ~ 100 万（最大 6.6 MB） | **进程退出，栈溢出** | **进程退出，栈溢出** | 抛 InvalidProtocolBufferException |

Google.Protobuf 抛的异常文本是 "Protocol message had too many levels of nesting.  May be malicious.  Use CodedInputStream.SetRecursionLimit() to increase the depth limit."。

结论：这一轮手造的伪造长度 / 数量包，1.22.0 全部止于抛异常，1.21.4 有两个包直接把进程打死；**但 1.22.0 没有挡住栈溢出，也没有挡住 Brotli 字段的 134 MB 分配**，这两样只能靠契约（第 5、6 条）；栈溢出不是托管异常，try/catch 接不住。Google.Protobuf 对同一个递归消息到 102 层就抛异常，试到 100 万层也只是抛异常。栈溢出的临界层数跟线程栈大小有关，换机器会变，量级是几千层、几十 KB。

## 局限

- 只有服务端侧 .NET 10 JIT 的数据；Unity（Mono / IL2CPP）客户端侧未测。
- 攻击包实测只覆盖上一节列出的那几种形状；Google.Protobuf 只对照了递归深度一项。
- InProcessEmit 在同一进程内跑所有基准，相对倍数可信，绝对值比独立进程略偏乐观。
- Aoi 一组是机器有负载时测的。
- sproto 的速度是 2020 年那个移植（基于 Stream 逐字节读写）的数字，不是 sproto 格式的理论上限。
- sproto/fixed-int 是换了一种数值表示（坐标 ×1000 的整数），不是同一份数据的更小编码。
- MemoryPack 的官方立场是 2026-12-03 的 README 原文，之后可能再变。

## 目录内容

```
memorypack-vs-protobuf/
├─ README.md                         本文：结论、数据摘表、怎么复现
├─ results/                          结论依据的全部报表，原样拷自测试工程
│  ├─ sizes.md / sizes.csv           体积
│  ├─ speed.md                       速度相对表（speed-report.ps1 从 bench/results 的 csv 汇出）
│  ├─ compat.md                      版本兼容
│  ├─ fuzz/                          稳定性：summary.md 汇总 + 41 份逐编解码器明细 + status.txt 子进程结局
│  ├─ sp-xcheck.md, sp-xcheck/xcheck.txt   sproto 交叉核对（.bin 样本可由 sp-xcheck 重新生成，未随档）
│  ├─ attack/probes-<版本>.txt        攻击包实测的逐探针结局，1.22.0 / 1.21.4 各一份（run_probes.py 汇出）
│  ├─ bench/results/                 BenchmarkDotNet 原始报告，每个形状 md / csv / html
│  └─ bench/SerBench.Bench.AoiBench-20261202-*.log   Aoi 三次运行 BenchmarkDotNet 自己落的日志（报表只有最后一次的，前两次只剩日志）
└─ src/                              测试工程源码快照
   ├─ README.md                      工程自己的说明：怎么跑、结果怎么读、注意事项
   ├─ SerBench.csproj, *.cs, Bench/, Formats/, tools/
   ├─ attack-lab/                    攻击包实测工程：AttackLab.csproj, Program.cs, Protos/, run_probes.py
   └─ ext/sproto-Csharp/COMMIT.txt   csproj 链入的 8 个 sproto-Csharp 源文件的来源；源文件不入库，取法见"复现"
```

不入库、由 aix 的 `.gitignore` 挡掉的（本机磁盘上还在）：`results/bench/` 里另外五个形状的日志和 `results/bench-logs/`（和 `bench/results/` 的报表是同一次运行）、`results/compat-console.log` 与 `results/fuzz-console.log`（数据行与 `compat.md`、`fuzz/summary.md` 相同）、`src/ext/sproto-Csharp/src/` 的 8 个源文件（上游没有许可证）。

## 复现

`src/` 是快照，不要在 aix 仓库里直接 build：仓库根目录的 `Directory.Build.props` / `Directory.Packages.props` 会被仓内任何 csproj 继承。把 `src/` 拷到仓库外，按 `src/README.md` 跑：

```powershell
dotnet build -c Release
dotnet run -c Release -- sizes          # 体积 -> results/sizes.md
dotnet run -c Release -- compat         # 版本兼容 -> results/compat.md
dotnet run -c Release -- fuzz           # 稳定性 -> results/fuzz/summary.md
dotnet run -c Release -- bench --filter '*'   # 速度 -> results/bench/（六个形状合计约 10 分钟，期间别让机器干别的重活）
powershell -NoProfile -ExecutionPolicy Bypass -File tools\speed-report.ps1   # -> results/speed.md
```

sproto 交叉核对另外需要 cloudwu/sproto 的 clone 和 lpeg 1.1.0 源码，步骤见 `src/README.md`；C core 固定从 `5b63245` 编，原因见上文"参考实现的一处回归"。本机的可运行工程在 `D:\WORKSPACE\ninecell\serlab`。

SerBench.csproj 链入的 8 个 sproto-Csharp 源文件不入库（上游仓库没有许可证），新克隆下来的 `src/` 里没有它们，直接 build 会报 8 个 CS2001。先按固定提交取回，在拷出来的 `src/` 里跑，需要联网：

```powershell
$commit = '1291063e57ac40406575f49787fa7645ea6da1e6'
$files = 'SprotoTypeBase','SprotoTypeFieldOP','SprotoTypeSerialize','SprotoTypeDeserialize','SprotoTypeReader','SprotoTypeSize','SprotoStream','SprotoPack'
$dst = 'ext\sproto-Csharp\src'; New-Item -ItemType Directory -Force -Path $dst | Out-Null
$files | ForEach-Object { Invoke-WebRequest -UseBasicParsing "https://raw.githubusercontent.com/lvzixun/sproto-Csharp/$commit/src/$($_).cs" -OutFile "$dst\$($_).cs" }
```

攻击包实测的工程在 `src/attack-lab/`（SerBench.csproj 不引用它），同样先拷到仓库外再跑。有的探针会让进程直接退出，所以整套探针经 `run_probes.py` 放在子进程里跑，不要直接 `AttackLab probe <名字>`：

```powershell
cd attack-lab
dotnet build -c Release -o bin\1.22.0
dotnet build -c Release -p:MemoryPackVersion=1.21.4 -o bin\1.21.4
python -I run_probes.py bin\1.22.0\AttackLab.exe probes-1.22.0.txt 1.22.0 100,101,110,120,150,200,300,2000,2500,2700,2900,3000,4000,100000,1000000
python -I run_probes.py bin\1.21.4\AttackLab.exe probes-1.21.4.txt 1.21.4 100,101,110,120,150,200,300,2000,2500,2700,2900,3000,4000,100000,1000000
```

最后一个参数是要试的嵌套层数（逗号分隔），对应"客户端链路仍要用 MemoryPack 时的注意事项"一节的深度表；表里的 102 层不在这份清单里，是单独跑的。

## 依据

路径相对本目录。

- 体积：`results/sizes.md`
- 速度与分配：`results/speed.md`；原始数据 `results/bench/results/*-report.csv`；Aoi 三次运行 `results/bench/SerBench.Bench.AoiBench-20261202-*.log`
- 稳定性：`results/fuzz/summary.md`（末尾 Red flags）；逐探针明细 `results/fuzz/<形状>_<编解码器>.txt`
- 版本兼容：`results/compat.md`
- sproto 字节数与参考实现一致：`results/sp-xcheck.md`、`results/sp-xcheck/xcheck.txt`
- MemoryPack 官方立场：https://github.com/Cysharp/MemoryPack 的 README 顶部 `[!IMPORTANT]`；1.22.0 更新说明 https://github.com/Cysharp/MemoryPack/releases/tag/1.22.0；安全修复 PR https://github.com/Cysharp/MemoryPack/pull/477
- 攻击包实测：`results/attack/probes-1.22.0.txt`、`results/attack/probes-1.21.4.txt`（`src/attack-lab/run_probes.py` 汇出的逐探针结局）；`System.Type` 成员那一行和 102 层（MemoryPack、Google.Protobuf 各一行）是之后单独跑的，不在这两个文件里；Google.Protobuf 对照用的是工程里的 `Protos\node.proto`
- MemoryPack 源码（tag 1.22.0，本机只读克隆 `D:\WORKSPACE\ninecell\serlab\obj\ref\memorypack-1.22.0`，路径相对克隆根目录）：
  - 负数拒绝：`src/MemoryPack.Core/MemoryPackReader.cs:75-88`（`GetSpanReference`）、`:158-207`（`Advance` / `TryAdvanceSequence`）；1.21.4 同位置写的是 `sizeHint <= bufferLength` 和 `rest < 0`，看旧代码用 `git show 1.21.4:src/MemoryPack.Core/MemoryPackReader.cs`
  - 字符串：`src/MemoryPack.Core/MemoryPackReader.cs:373-462`（`ReadString` / `ReadUtf16` / `ReadUtf8`）
  - 递归：`src/MemoryPack.Generator/MemoryPackGenerator.Emitter.cs:464-594`（生成的 Deserialize 对成员类型逐层调用，没有深度计数）
  - Brotli 上限 128 MiB：`src/MemoryPack.Core/Compression/BrotliFormatter.cs:14`；解压上限在分配之前检查（`:189-195`），但检查通过后先 `string.Create` 再解压（`:215`）：`src/MemoryPack.Core/Formatters/StringFormatter.cs`；字段级上限参数 `DecompressionSizeLimit`：`src/MemoryPack.Core/CustomFormatterAttributes.cs:86-98`
  - 二维数组先分配后校验维度（1.21.4）：`src/MemoryPack.Core/Formatters/MultiDimensionalArrayFormatters.cs:86`
  - Union 标签只认登记过的：`src/MemoryPack.Generator/MemoryPackGenerator.Emitter.cs:1179`（`EmitUnionDeserializeBody`）
  - `System.Type` 成员按名字解析：`src/MemoryPack.Core/Formatters/TypeFormatter.cs:49`（`Type.GetType(typeName, throwOnError: true)`）
- sproto-Csharp 未校验长度先分配：`src/ext/sproto-Csharp/src/SprotoTypeDeserialize.cs:259-264`（源文件不入库，取法见"复现"）
- 参考实现回归：cloudwu/sproto @ `e93fd5a` 的 `sproto.c:119-122`（`todword` 返回 `size_t`）、`sproto.c:1243-1245`（64 位解码路径）；`5b63245` 的 `todword` 仍是 `uint32_t`。源码不在本目录，固定提交的提取方式见 `src/tools/build-sproto-xcheck-deps.cmd`
- 交叉核对实现：`src/SpCross.cs:155-169`（等待与超时）、`:222`（逐类型比对）；`src/tools/sp-xcheck.lua:114`（pack 的是同一份 C# 字节）
- Aoi 有负载的说明：`src/README.md`"怎么跑"一节
