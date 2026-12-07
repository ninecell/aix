# serlab — 客户端/服务端协议格式对比基准

同一台机器、同一份样本数据，对比几种二进制序列化格式在 **体积、编码/解码速度、抗坏数据稳定性、版本兼容** 四方面的表现。
用途是给 C# 客户端 + C# 服务端选协议格式提供实测数据，不是通用性能测试。

## 对比对象

| 代号 | 库 | 版本 | 说明 |
|---|---|---|---|
| MemoryPack/Object | Cysharp/MemoryPack | 1.22.0 | 默认模式，固定宽度整数，无字段标签 |
| MemoryPack/VersionTolerant | 同上 | 1.22.0 | `GenerateType.VersionTolerant` + `SerializeLayout.Sequential`，每个成员带长度前缀 |
| MemoryPack/struct-array | 同上 | 1.22.0 | 仅 Aoi 形状：实体改成 unmanaged struct 数组，整块内存拷贝 |
| Google.Protobuf | Google.Protobuf | 3.36.2 | protoc 生成代码（Grpc.Tools 2.86.0，不生成 gRPC 桩） |
| protobuf-net | protobuf-net | 3.4.51 | 特性标注，运行时模型 |
| sproto | lvzixun/sproto-Csharp | 源码链入 | 第三方纯 C# 移植（最后提交 2020-08），原样编码 |
| sproto/packed | 同上 | | 编码后再做 sproto 的 0 压缩 |
| sproto/fixed-int、sproto/fixed-int packed | 同上 | | 坐标从 double 换成 ×1000 的整数；进体积表和稳定性测试，不进速度基准 |

体积表 41 个编解码器全部参与；速度基准只跑 `Speed = true` 的 37 个（fixed-int 变体除外）。

## 消息形状（Shapes.cs）

| 形状 | 内容 | 模拟场景 |
|---|---|---|
| Move | id + x/y/z/yaw + seq | 移动同步，小包高频 |
| Aoi | 40 个实体（id/type/x/y/z/hp） | 视野广播 |
| Chat | uid + 4 字名字 + 93 字节文本（28 个中文字符 + 9 个 ASCII）+ 时间 + 频道 | 带字符串 |
| Bag | 100 个道具（uid/cfgId/数量/等级/品质） | 大量小整数 |
| Rank | 50 条（名次/名字/分数/头像） | 整数 + 字符串混合 |
| Map | 1024 个 0..65535 的整数 | 纯整数数组 |

样本用固定随机种子（`Sample.Seed`）生成，所有编解码器拿到的是同一份数据。

## 怎么跑

```powershell
# 在 serlab 目录下，一律 -c Release
dotnet build -c Release
dotnet run -c Release -- sizes              # 体积表 -> results/sizes.md / sizes.csv
dotnet run -c Release -- compat             # 版本兼容 -> results/compat.md
dotnet run -c Release -- fuzz               # 稳定性 -> results/fuzz/summary.md（41 个子进程，6 个并行）
dotnet run -c Release -- bench --filter '*' # 速度基准 -> results/bench/
dotnet run -c Release -- all                # 以上全部

# 六个形状的 bench 都跑完后，把 CSV 汇成一张相对倍数表 -> results/speed.md
powershell -NoProfile -ExecutionPolicy Bypass -File tools\speed-report.ps1

# sproto 交叉核对（可选）：参考实现（cloudwu/sproto）读不读得懂 sproto-Csharp 编出的字节
git clone https://github.com/cloudwu/sproto ext/sproto-lua-upstream   # 参考实现源码（Lua 文件 + C core 的源码）
# 再把 lpeg 1.1.0 的源码包（https://www.inf.puc-rio.br/~roberto/lpeg/lpeg-1.1.0.tar.gz）解到 ext\lpeg-src\lpeg-1.1.0
tools\build-sproto-xcheck-deps.cmd                                  # 用 VS 的 cl.exe 编出 ext/sproto-lua-build/sproto/core.dll 和 lpeg.dll
dotnet run -c Release -- sp-xcheck                                  # -> results/sp-xcheck.md（可选参数：lua 可执行文件路径，默认 PATH 里的 lua）
```

交叉核对要用 **和编 C core 时同一个 Lua** 跑：`build-sproto-xcheck-deps.cmd` 默认按本机的 Lua 5.4 安装目录（`C:\Users\Administrator\AppData\Local\Programs\Lua`，链接 `lua54.lib`）编，所以是 Lua 5.4。
本机 PATH 里的 `lua` 就是这个 5.4，直接 `dotnet run -c Release -- sp-xcheck` 即可；换机器时若 PATH 里排前面的是别的 Lua 或 LuaJIT，就把 5.4 的 `lua.exe` 路径当参数传进去。
`tools\sp-xcheck.lua` 开头会断言 `_VERSION` 是 Lua 5.4，不对就直接报错，不会拿错版本的 C core 去跑。
编完后 `ext\sproto-lua-build\` 下只留两个 dll 和 `src\`（钉住提交的 C 源码 + `COMMIT.txt`），`.obj`、链接产生的 `.lib/.exp` 脚本自己清掉。

`bench` 后面可以接 BenchmarkDotNet 的参数，例如 `--filter '*MoveBench*'` 只跑一个形状（约 2 分钟）；
不给参数时默认等于 `--filter '*'`（BenchmarkDotNet 没拿到 filter 会弹交互菜单）。
**跑 bench 期间别让机器干别的重活**：实测 Aoi 这一组在旁边有一个游戏（占 ~5.5 个核）时跑，绝对值比空载慢约 1.5 倍（基准线程被调度到 E 核），倍数关系三次一致。
`results/speed.md` 里的 **Aoi 一节就是有游戏在跑时测的**，其余五个形状是空载测的；所以 Aoi 那一节只看括号里的倍数，别拿绝对值和别的形状比。
要刷新 Aoi：`dotnet run -c Release -- bench --filter '*AoiBench*'`，跑完再执行一次 `tools\speed-report.ps1`。
`fuzz-summary` 只用已有的 `results/fuzz/*.txt` 重出汇总（改汇总格式时用，不重跑子进程），小节里的子进程结局（ok / CRASH / HANG）取自 `results/fuzz/status.txt`；
带编解码器 key 时只汇总那个子集，写到 `summary-subset.md`，不动全量汇总，也不动 `status.txt`。

## 结果怎么读

- **sizes.md**：每个形状按字节数排序，并给出相对最小者的倍数。字节数**不含**自定义包头（3 字节包头对所有格式都一样，比较时可以忽略）。
- **speed.md**：六个形状 × 四个动作的平均耗时和分配量，括号里是相对 MemoryPack/Object 的倍数，`-` 表示该基准失败或没跑。原始报告在 **bench/**（BenchmarkDotNet 的 Markdown/HTML/CSV）：
  - `Encode` / `Decode`：普通写法，每次产出新的 `byte[]` / 新对象。
  - `EncodeReuse` / `DecodeReuse`：各家 API 允许的最省分配写法（写进复用的缓冲 / 覆写已有的对象）。
    **复用了什么各家不一样，这两列只在同一个库内部比较才有意义**：MemoryPack 覆写整个对象；Google.Protobuf 和 protobuf-net 是先清空集合再合并；sproto 只复用了 Stream 和对象壳，里面的数据照样新建，packed 变体的 pack 步骤永远产出新数组。
- **fuzz/summary.md**：五个阶段——截断（每个前缀长度）、随机翻 1 位、随机改 1 字节、整包随机垃圾、恶意长度前缀（int32 最大/最小值、2G varint 写到包内各个偏移）。
  每个探针的结局分四类：抛异常（按异常类型计数）、解码出不同内容（ok-diff）、解码出原样内容（ok-same）、**没抛异常却返回 null**（null，调用方拿到的是空对象）。
  每个阶段另记单次最大分配量和最慢耗时（只计解码本身；6 个子进程并行，耗时只能看量级）。
  每个编解码器一个小节，标明子进程结局（ok / CRASH / HANG）和结果文件是否完整（以末行 `DONE` 为准）；`results/fuzz/status.txt` 落盘每个子进程的结局（跑子集时只更新子集那几行）。
  末尾 "Red flags" 汇总：子进程异常退出/超时、结果文件不完整、危险异常类型（OutOfMemory / StackOverflow / AccessViolation）、任何阶段出现单次分配超 1 MB、返回 null。
- **compat.md**：给 Move 加一个字段（末尾追加 / 中间插入），新旧类型互解对方的字节，只看六个老字段对不对：`ok` / `SILENT CORRUPTION`（不报错但老字段错了）/ `throws X`。
- **sp-xcheck.md**（可选）：sproto-Csharp 和参考实现的交叉核对。参考实现解码 sproto-Csharp 编出的样本字节、再重新编码，回到 sproto-Csharp 解码比对样本。结论看四列：两边各自编码是否逐字节相同、参考实现能否读 C# 字节、C# 能否读参考实现的字节、**同一份 C# 原样字节两边的 `sproto.pack` 结果是否逐字节相同**。
  某个类型在参考实现那边失败时，该行后几格写 `-`、失败原因写进 "reference reads C# bytes" 一格；lua 起不来（路径不对 / 不是 5.4 / 超时）或 SerBench 自己中途出错时，结果文件只写一段失败说明（带生成时间，旧结果一并覆盖）。这几种情况 `sp-xcheck` 的退出码都是 1。
  2026-12-02 的结果：8 个类型（含 double 版和整数版）**全部逐字节相同，pack 结果也相同**，即体积表里的 sproto 字节数就是格式本身的字节数。

## 注意事项

- 速度基准用 BenchmarkDotNet 的 InProcessEmitToolchain 在同一进程内跑：默认路径会给每个基准另生成一个工程重新编译再跑，这里省掉那一步，直接在本进程里跑生成的基准代码。代价：所有基准共用一个 Release 进程（JIT 状态一致、工作站 GC），相对比较可信，绝对值比独立进程略偏乐观。
- 只有服务端侧 .NET 10 JIT 的数据；Unity（Mono / IL2CPP）客户端侧未测。
- sproto 的速度数字反映的是 sproto-Csharp 这个 2020 年起没再维护的实现（基于 Stream、逐字节读写），不是 sproto 格式的理论上限。体积数字已和参考实现交叉核对（见 sp-xcheck.md）。
- 参考实现（cloudwu/sproto）**当前 master 的 C core 有一处回归**，交叉核对因此固定用旧提交 `5b63245`（2025-12-29）编 C core：
  `e93fd5a`（2026-08-15，PR #123 "Reject overflowing field-size prefixes"）把 `todword()` 的返回类型从 `uint32_t` 改成了 `size_t`，而函数体 `p[0] | p[1]<<8 | p[2]<<16 | p[3]<<24` 是有符号 int，
  最高字节 ≥ 0x80 的 dword 从此被符号扩展成 `0xFFFFFFFF........`。64 位解码路径里 `low | hi<<32` 的高 32 位因此全被置 1：
  **低 32 位的最高位为 1 的 double / 64 位整数会被解成垃圾（double 表现为 NaN），参考实现自己编的字节自己都解不回来**（随机坐标大约一半中招）。
  复现：把 `tools\build-sproto-xcheck-deps.cmd` 里的 `SPROTO_COMMIT` 改成 `e93fd5a`，重编、重跑 sp-xcheck，Move/Aoi 两行会变成 bytes identical = no、C# reads reference bytes = MISMATCH。
  这只影响用参考实现（skynet）的那一侧；C# 对 C# 双方都用 sproto-Csharp，不受影响。
- sproto/fixed-int 不是"同一份数据的更小编码"，而是换了一种数值表示：坐标从 8 字节定长 double 变成 ×1000 的整数（精度 0.001；sproto 的整数没有 varint，小于 0x7fff 的内联在字段槽里，其余定长 4 字节，超过 32 位才用 8 字节）。它说明的是 sproto 在纯整数协议下能到多大，不能和 double 版直接互换。
- 覆写解码（`DecodeReuse`）的坑：protobuf-net 的 `Serializer.Deserialize(data, existing)` 和 Google.Protobuf 的 `MergeFrom` 对集合成员都是**追加**不是替换，覆写前要先清空集合（`PbnCodec.DecodeInto` / `GpbCodec.DecodeInto`）；MemoryPack 的 `Deserialize(span, ref target)` 是真正的覆写。
  `Codec.Init()` 里有自检：覆写连解两次必须都和样本一致（追加语义会在第二次暴露），复用编码连写两次必须和普通编码逐字节相同，任何编解码器过不了就直接抛异常，不会带着坏数据进基准。
- protobuf-net 没有直接写 `byte[]` 的入口，只有 `IBufferWriter<byte>`：`Encode` 列的分配量包含测试代码里 `ArrayBufferWriter` 自身的扩容，是测试代码的成本；看库自己的分配量请看 `EncodeReuse`（复用同一个 writer）。
- `tools/speed-report.ps1` 必须保持 UTF-8 BOM：Windows PowerShell 5.1 读无 BOM 的中文注释会把换行吃掉，直接报语法错。
  脚本只认 `Move/Aoi/Chat/Bag/Rank/Map` 六个形状：文件名解析不出形状、形状不在这六个里、截短的编解码器名还原不出唯一结果，都直接报错退出，不会悄悄出一张缺行的表。
- `results/` 下的数据是 2026-12-02 在 i7-12700 / .NET SDK 10.0.400 上跑出来的。
