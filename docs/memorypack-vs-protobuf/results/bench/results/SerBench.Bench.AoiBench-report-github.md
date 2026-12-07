```

BenchmarkDotNet v0.15.8, Windows 10 (10.0.19044.6809/21H2/November2021Update)
12th Gen Intel Core i7-12700 2.10GHz, 1 CPU, 20 logical and 12 physical cores
.NET SDK 10.0.400
  [Host] : .NET 10.0.11 (10.0.11, 10.0.1126.37416), X64 RyuJIT x86-64-v3

Toolchain=InProcessEmitToolchain  IterationCount=15  IterationTime=150ms  
LaunchCount=1  WarmupCount=3  

```
| Method      | Codec                | Mean         | Error      | StdDev     | Gen0   | Gen1   | Allocated |
|------------ |--------------------- |-------------:|-----------:|-----------:|-------:|-------:|----------:|
| **Encode**      | **Google.Protobuf**      |  **1,196.72 ns** |  **42.011 ns** |  **39.297 ns** | **0.0926** |      **-** |    **1240 B** |
| Decode      | Google.Protobuf      |  1,852.20 ns |  96.981 ns |  90.716 ns | 0.2680 |      - |    3528 B |
| EncodeReuse | Google.Protobuf      |  1,009.97 ns |  10.053 ns |   8.395 ns |      - |      - |         - |
| DecodeReuse | Google.Protobuf      |  1,559.72 ns |  14.271 ns |  13.349 ns | 0.1812 |      - |    2408 B |
| **Encode**      | **MemoryPack/Object**    |    **346.02 ns** |  **25.949 ns** |  **24.272 ns** | **0.0905** |      **-** |    **1192 B** |
| Decode      | MemoryPack/Object    |    512.42 ns |  22.052 ns |  20.628 ns | 0.1727 |      - |    2288 B |
| EncodeReuse | MemoryPack/Object    |    216.45 ns |   7.350 ns |   6.875 ns |      - |      - |         - |
| DecodeReuse | MemoryPack/Object    |    405.08 ns |  45.966 ns |  40.748 ns |      - |      - |         - |
| **Encode**      | **Memor(...)erant [26]** |    **662.86 ns** |  **37.949 ns** |  **33.641 ns** | **0.1089** |      **-** |    **1432 B** |
| Decode      | Memor(...)erant [26] |  1,285.08 ns |  81.750 ns |  76.469 ns | 0.1743 |      - |    2288 B |
| EncodeReuse | Memor(...)erant [26] |    589.33 ns |  32.665 ns |  30.555 ns |      - |      - |         - |
| DecodeReuse | Memor(...)erant [26] |    979.55 ns |  62.494 ns |  58.457 ns |      - |      - |         - |
| **Encode**      | **Memor(...)array [23]** |    **164.44 ns** |   **6.521 ns** |   **5.780 ns** | **0.0878** |      **-** |    **1152 B** |
| Decode      | Memor(...)array [23] |    168.63 ns |   7.972 ns |   7.457 ns | 0.0889 |      - |    1168 B |
| EncodeReuse | Memor(...)array [23] |     62.26 ns |   2.648 ns |   2.477 ns |      - |      - |         - |
| DecodeReuse | Memor(...)array [23] |     39.44 ns |   1.594 ns |   1.491 ns |      - |      - |         - |
| **Encode**      | **protobuf-net**         |  **6,534.41 ns** | **234.121 ns** | **218.997 ns** | **0.7519** |      **-** |   **10096 B** |
| Decode      | protobuf-net         |  3,809.93 ns | 144.397 ns | 135.069 ns | 0.1561 |      - |    2288 B |
| EncodeReuse | protobuf-net         |  5,927.64 ns | 101.004 ns |  84.343 ns | 0.4310 |      - |    5768 B |
| DecodeReuse | protobuf-net         |  3,757.53 ns |  48.574 ns |  43.059 ns | 0.1548 |      - |    2264 B |
| **Encode**      | **sproto**               | **11,320.44 ns** | **171.461 ns** | **151.996 ns** | **0.8214** |      **-** |   **10992 B** |
| Decode      | sproto               |  5,606.19 ns |  91.704 ns |  85.780 ns | 0.8271 |      - |   11024 B |
| EncodeReuse | sproto               |  5,734.50 ns | 154.726 ns | 144.730 ns |      - |      - |      32 B |
| DecodeReuse | sproto               |  6,122.18 ns | 461.162 ns | 431.371 ns | 0.8172 | 0.0389 |   10824 B |
| **Encode**      | **sproto/packed**        | **17,276.15 ns** | **836.211 ns** | **782.192 ns** | **0.9242** |      **-** |   **12504 B** |
| Decode      | sproto/packed        | 10,894.13 ns | 573.692 ns | 536.632 ns | 1.0417 |      - |   13745 B |
| EncodeReuse | sproto/packed        | 11,721.59 ns | 317.217 ns | 264.890 ns | 0.0698 |      - |    1544 B |
| DecodeReuse | sproto/packed        | 11,157.78 ns | 356.512 ns | 316.038 ns | 1.0057 | 0.0718 |   13544 B |
