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
| **Encode**      | **Google.Protobuf**      |  **7,791.87 ns** | **516.846 ns** | **483.458 ns** | **0.1944** |      **-** |    **2904 B** |
| Decode      | Google.Protobuf      |  4,400.50 ns |  78.820 ns |  65.818 ns | 0.6363 |      - |    8584 B |
| EncodeReuse | Google.Protobuf      |  6,985.76 ns | 248.906 ns | 220.649 ns |      - |      - |         - |
| DecodeReuse | Google.Protobuf      |  3,129.51 ns | 377.225 ns | 352.857 ns |      - |      - |     168 B |
| **Encode**      | **MemoryPack/Object**    |    **178.31 ns** |   **5.612 ns** |   **5.250 ns** | **0.3148** |      **-** |    **4128 B** |
| Decode      | MemoryPack/Object    |    192.97 ns |   3.960 ns |   3.511 ns | 0.3169 | 0.0038 |    4144 B |
| EncodeReuse | MemoryPack/Object    |     72.40 ns |   0.490 ns |   0.382 ns |      - |      - |         - |
| DecodeReuse | MemoryPack/Object    |     43.34 ns |   0.206 ns |   0.172 ns |      - |      - |         - |
| **Encode**      | **Memor(...)erant [26]** |    **177.69 ns** |   **3.315 ns** |   **2.939 ns** | **0.3139** |      **-** |    **4128 B** |
| Decode      | Memor(...)erant [26] |    198.06 ns |   3.559 ns |   3.329 ns | 0.3159 | 0.0041 |    4144 B |
| EncodeReuse | Memor(...)erant [26] |     68.47 ns |   0.497 ns |   0.388 ns |      - |      - |         - |
| DecodeReuse | Memor(...)erant [26] |     48.59 ns |   2.290 ns |   2.143 ns |      - |      - |         - |
| **Encode**      | **protobuf-net**         |  **6,273.19 ns** |  **70.976 ns** |  **66.391 ns** | **0.7510** |      **-** |   **10112 B** |
| Decode      | protobuf-net         |  6,451.12 ns |  70.858 ns |  66.280 ns | 0.3005 |      - |    4144 B |
| EncodeReuse | protobuf-net         |  5,645.80 ns |  48.380 ns |  45.255 ns |      - |      - |         - |
| DecodeReuse | protobuf-net         |  6,196.82 ns |  44.385 ns |  39.346 ns | 0.2875 |      - |    4120 B |
| **Encode**      | **sproto**               |  **9,588.89 ns** | **235.589 ns** | **220.370 ns** | **1.5306** |      **-** |   **20592 B** |
| Decode      | sproto               |  3,173.05 ns | 170.846 ns | 159.809 ns | 1.2848 | 0.0414 |   16840 B |
| EncodeReuse | sproto               |  3,487.60 ns |  18.598 ns |  16.487 ns |      - |      - |         - |
| DecodeReuse | sproto               |  3,104.83 ns |  70.152 ns |  65.620 ns | 1.2693 | 0.0604 |   16640 B |
| **Encode**      | **sproto/packed**        | **16,125.72 ns** | **169.342 ns** | **158.402 ns** | **1.7331** |      **-** |   **23176 B** |
| Decode      | sproto/packed        |  8,659.55 ns | 200.681 ns | 167.577 ns | 1.5909 | 0.0568 |   20977 B |
| EncodeReuse | sproto/packed        |  9,398.49 ns |  62.229 ns |  58.209 ns | 0.1881 |      - |    2584 B |
| DecodeReuse | sproto/packed        |  8,665.08 ns | 281.333 ns | 263.159 ns | 1.5397 | 0.0570 |   20776 B |
