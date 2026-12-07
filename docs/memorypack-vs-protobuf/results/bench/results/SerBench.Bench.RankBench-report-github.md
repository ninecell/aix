```

BenchmarkDotNet v0.15.8, Windows 10 (10.0.19044.6809/21H2/November2021Update)
12th Gen Intel Core i7-12700 2.10GHz, 1 CPU, 20 logical and 12 physical cores
.NET SDK 10.0.400
  [Host] : .NET 10.0.11 (10.0.11, 10.0.1126.37416), X64 RyuJIT x86-64-v3

Toolchain=InProcessEmitToolchain  IterationCount=15  IterationTime=150ms  
LaunchCount=1  WarmupCount=3  

```
| Method      | Codec                | Mean       | Error    | StdDev   | Gen0   | Gen1   | Allocated |
|------------ |--------------------- |-----------:|---------:|---------:|-------:|-------:|----------:|
| **Encode**      | **Google.Protobuf**      | **1,420.3 ns** | **13.32 ns** | **11.12 ns** | **0.0775** |      **-** |    **1104 B** |
| Decode      | Google.Protobuf      | 2,024.0 ns | 25.62 ns | 23.97 ns | 0.4149 |      - |    5472 B |
| EncodeReuse | Google.Protobuf      | 1,327.5 ns |  5.04 ns |  4.21 ns |      - |      - |         - |
| DecodeReuse | Google.Protobuf      | 1,741.0 ns | 21.96 ns | 19.47 ns | 0.3227 |      - |    4352 B |
| **Encode**      | **MemoryPack/Object**    |   **528.2 ns** |  **8.12 ns** |  **7.59 ns** | **0.1249** |      **-** |    **1648 B** |
| Decode      | MemoryPack/Object    |   871.2 ns | 18.86 ns | 17.65 ns | 0.3211 |      - |    4232 B |
| EncodeReuse | MemoryPack/Object    |   448.8 ns |  2.49 ns |  2.21 ns |      - |      - |         - |
| DecodeReuse | MemoryPack/Object    |   811.5 ns |  7.48 ns |  6.63 ns | 0.1344 |      - |    1784 B |
| **Encode**      | **Memor(...)erant [26]** |   **927.4 ns** | **13.22 ns** | **11.72 ns** | **0.1386** |      **-** |    **1848 B** |
| Decode      | Memor(...)erant [26] | 1,336.2 ns | 22.49 ns | 21.04 ns | 0.3221 |      - |    4232 B |
| EncodeReuse | Memor(...)erant [26] |   831.0 ns |  6.72 ns |  6.29 ns |      - |      - |         - |
| DecodeReuse | Memor(...)erant [26] | 1,167.3 ns | 12.35 ns | 11.56 ns | 0.1343 |      - |    1784 B |
| **Encode**      | **protobuf-net**         | **4,084.7 ns** | **22.55 ns** | **19.99 ns** | **0.5968** |      **-** |    **7888 B** |
| Decode      | protobuf-net         | 3,480.5 ns | 23.92 ns | 21.20 ns | 0.3033 |      - |    4232 B |
| EncodeReuse | protobuf-net         | 3,984.2 ns | 56.70 ns | 47.35 ns | 0.4244 |      - |    5768 B |
| DecodeReuse | protobuf-net         | 3,472.3 ns | 13.59 ns | 11.35 ns | 0.3041 |      - |    4208 B |
| **Encode**      | **sproto**               | **4,875.0 ns** | **33.58 ns** | **28.04 ns** | **0.5557** |      **-** |    **7568 B** |
| Decode      | sproto               | 3,765.0 ns | 28.87 ns | 25.59 ns | 1.2146 | 0.0506 |   16121 B |
| EncodeReuse | sproto               | 2,965.9 ns | 43.26 ns | 40.46 ns | 0.1183 |      - |    1744 B |
| DecodeReuse | sproto               | 3,768.7 ns | 34.76 ns | 30.81 ns | 1.2092 | 0.1008 |   15920 B |
| **Encode**      | **sproto/packed**        | **7,610.7 ns** | **49.40 ns** | **41.25 ns** | **0.6122** |      **-** |    **8640 B** |
| Decode      | sproto/packed        | 5,972.4 ns | 48.87 ns | 43.32 ns | 1.3358 | 0.0405 |   17825 B |
| EncodeReuse | sproto/packed        | 5,598.1 ns | 44.45 ns | 39.41 ns | 0.1863 |      - |    2816 B |
| DecodeReuse | sproto/packed        | 5,984.2 ns | 81.33 ns | 72.10 ns | 1.3129 | 0.1194 |   17625 B |
