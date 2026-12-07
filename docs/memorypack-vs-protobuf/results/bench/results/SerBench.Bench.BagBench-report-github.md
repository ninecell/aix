```

BenchmarkDotNet v0.15.8, Windows 10 (10.0.19044.6809/21H2/November2021Update)
12th Gen Intel Core i7-12700 2.10GHz, 1 CPU, 20 logical and 12 physical cores
.NET SDK 10.0.400
  [Host] : .NET 10.0.11 (10.0.11, 10.0.1126.37416), X64 RyuJIT x86-64-v3

Toolchain=InProcessEmitToolchain  IterationCount=15  IterationTime=150ms  
LaunchCount=1  WarmupCount=3  

```
| Method      | Codec                | Mean        | Error     | StdDev    | Gen0   | Gen1   | Allocated |
|------------ |--------------------- |------------:|----------:|----------:|-------:|-------:|----------:|
| **Encode**      | **Google.Protobuf**      |  **2,148.6 ns** |  **47.95 ns** |  **44.86 ns** | **0.1399** |      **-** |    **1976 B** |
| Decode      | Google.Protobuf      |  3,056.6 ns |  41.75 ns |  37.01 ns | 0.5351 |      - |    7136 B |
| EncodeReuse | Google.Protobuf      |  1,886.6 ns |  36.51 ns |  34.15 ns |      - |      - |         - |
| DecodeReuse | Google.Protobuf      |  2,574.7 ns |  30.94 ns |  28.94 ns | 0.3743 |      - |    4968 B |
| **Encode**      | **MemoryPack/Object**    |    **447.8 ns** |  **10.58 ns** |   **9.38 ns** | **0.1907** |      **-** |    **2536 B** |
| Decode      | MemoryPack/Object    |    681.7 ns |  28.50 ns |  26.66 ns | 0.3672 | 0.0044 |    4848 B |
| EncodeReuse | MemoryPack/Object    |    358.2 ns |   2.83 ns |   2.51 ns |      - |      - |         - |
| DecodeReuse | MemoryPack/Object    |    686.4 ns |  40.76 ns |  38.12 ns |      - |      - |         - |
| **Encode**      | **Memor(...)erant [26]** |    **982.5 ns** |  **12.92 ns** |  **12.09 ns** | **0.2256** |      **-** |    **3032 B** |
| Decode      | Memor(...)erant [26] |  1,859.7 ns |  27.66 ns |  25.88 ns | 0.3671 |      - |    4848 B |
| EncodeReuse | Memor(...)erant [26] |    861.5 ns |   7.46 ns |   6.98 ns |      - |      - |         - |
| DecodeReuse | Memor(...)erant [26] |  1,489.4 ns |  16.39 ns |  14.53 ns |      - |      - |         - |
| **Encode**      | **protobuf-net**         |  **8,794.1 ns** | **102.84 ns** |  **91.16 ns** | **1.3298** |      **-** |   **17976 B** |
| Decode      | protobuf-net         |  5,847.9 ns |  54.90 ns |  51.35 ns | 0.3481 |      - |    4848 B |
| EncodeReuse | protobuf-net         |  8,500.4 ns |  96.11 ns |  89.90 ns | 0.9478 |      - |   12912 B |
| DecodeReuse | protobuf-net         |  5,850.1 ns |  52.46 ns |  40.96 ns | 0.3547 |      - |    4824 B |
| **Encode**      | **sproto**               |  **8,524.2 ns** |  **99.33 ns** |  **88.06 ns** | **0.8363** |      **-** |   **11232 B** |
| Decode      | sproto               |  6,287.5 ns |  77.77 ns |  68.94 ns | 1.9465 | 0.1269 |   25673 B |
| EncodeReuse | sproto               |  4,651.6 ns |  51.00 ns |  42.59 ns |      - |      - |      32 B |
| DecodeReuse | sproto               |  6,560.5 ns | 198.90 ns | 176.32 ns | 1.9373 | 0.2527 |   25473 B |
| **Encode**      | **sproto/packed**        | **12,988.2 ns** | **103.64 ns** |  **91.87 ns** | **0.9405** |      **-** |   **13048 B** |
| Decode      | sproto/packed        | 10,212.5 ns | 118.97 ns |  92.89 ns | 2.1478 | 0.1432 |   28633 B |
| EncodeReuse | sproto/packed        |  9,281.1 ns | 146.16 ns | 136.72 ns | 0.1221 |      - |    1848 B |
| DecodeReuse | sproto/packed        | 10,412.5 ns | 342.36 ns | 320.24 ns | 2.1051 | 0.2904 |   28433 B |
