```

BenchmarkDotNet v0.15.8, Windows 10 (10.0.19044.6809/21H2/November2021Update)
12th Gen Intel Core i7-12700 2.10GHz, 1 CPU, 20 logical and 12 physical cores
.NET SDK 10.0.400
  [Host] : .NET 10.0.11 (10.0.11, 10.0.1126.37416), X64 RyuJIT x86-64-v3

Toolchain=InProcessEmitToolchain  IterationCount=15  IterationTime=150ms  
LaunchCount=1  WarmupCount=3  

```
| Method      | Codec                | Mean      | Error     | StdDev    | Gen0   | Allocated |
|------------ |--------------------- |----------:|----------:|----------:|-------:|----------:|
| **Encode**      | **Google.Protobuf**      |  **85.88 ns** |  **2.597 ns** |  **2.429 ns** | **0.0165** |     **216 B** |
| Decode      | Google.Protobuf      | 143.90 ns |  4.243 ns |  3.969 ns | 0.0274 |     360 B |
| EncodeReuse | Google.Protobuf      |  63.82 ns |  0.429 ns |  0.401 ns |      - |         - |
| DecodeReuse | Google.Protobuf      | 118.79 ns |  2.245 ns |  2.100 ns | 0.0219 |     296 B |
| **Encode**      | **MemoryPack/Object**    |  **71.56 ns** |  **1.051 ns** |  **0.983 ns** | **0.0124** |     **168 B** |
| Decode      | MemoryPack/Object    |  84.22 ns |  0.885 ns |  0.785 ns | 0.0138 |     184 B |
| EncodeReuse | MemoryPack/Object    |  58.36 ns |  0.405 ns |  0.359 ns |      - |         - |
| DecodeReuse | MemoryPack/Object    |  72.39 ns |  1.281 ns |  1.198 ns | 0.0097 |     128 B |
| **Encode**      | **Memor(...)erant [26]** |  **83.35 ns** |  **1.160 ns** |  **1.028 ns** | **0.0130** |     **176 B** |
| Decode      | Memor(...)erant [26] |  96.49 ns |  1.378 ns |  1.289 ns | 0.0137 |     184 B |
| EncodeReuse | Memor(...)erant [26] |  70.45 ns |  0.395 ns |  0.350 ns |      - |         - |
| DecodeReuse | Memor(...)erant [26] |  80.99 ns |  1.028 ns |  0.961 ns | 0.0096 |     128 B |
| **Encode**      | **protobuf-net**         | **178.93 ns** |  **3.924 ns** |  **3.277 ns** | **0.0935** |    **1232 B** |
| Decode      | protobuf-net         | 301.17 ns |  2.665 ns |  2.493 ns | 0.0122 |     184 B |
| EncodeReuse | protobuf-net         | 108.14 ns |  0.803 ns |  0.751 ns |      - |         - |
| DecodeReuse | protobuf-net         | 298.56 ns |  1.377 ns |  1.221 ns | 0.0081 |     128 B |
| **Encode**      | **sproto**               | **352.46 ns** | **11.050 ns** | **10.336 ns** | **0.0596** |     **792 B** |
| Decode      | sproto               | 198.89 ns |  4.566 ns |  4.271 ns | 0.0424 |     560 B |
| EncodeReuse | sproto               | 186.70 ns |  5.177 ns |  4.589 ns | 0.0113 |     160 B |
| DecodeReuse | sproto               | 168.06 ns |  2.927 ns |  2.738 ns | 0.0240 |     328 B |
| **Encode**      | **sproto/packed**        | **665.32 ns** | **10.405 ns** |  **9.224 ns** | **0.0710** |     **952 B** |
| Decode      | sproto/packed        | 279.27 ns |  3.986 ns |  3.533 ns | 0.0556 |     728 B |
| EncodeReuse | sproto/packed        | 494.81 ns | 13.044 ns | 10.892 ns | 0.0231 |     320 B |
| DecodeReuse | sproto/packed        | 246.60 ns |  6.177 ns |  5.778 ns | 0.0374 |     496 B |
