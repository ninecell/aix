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
| **Encode**      | **Google.Protobuf**      |  **31.60 ns** |  **1.180 ns** |  **1.104 ns** | **0.0092** |     **120 B** |
| Decode      | Google.Protobuf      |  65.59 ns |  0.700 ns |  0.620 ns | 0.0171 |     224 B |
| EncodeReuse | Google.Protobuf      |  15.48 ns |  0.270 ns |  0.239 ns |      - |         - |
| DecodeReuse | Google.Protobuf      |  44.23 ns |  0.491 ns |  0.459 ns | 0.0127 |     168 B |
| **Encode**      | **MemoryPack/Object**    |  **18.10 ns** |  **0.160 ns** |  **0.125 ns** | **0.0042** |      **56 B** |
| Decode      | MemoryPack/Object    |  26.75 ns |  0.418 ns |  0.391 ns | 0.0037 |      48 B |
| EncodeReuse | MemoryPack/Object    |  19.57 ns |  0.091 ns |  0.076 ns |      - |         - |
| DecodeReuse | MemoryPack/Object    |  18.43 ns |  0.389 ns |  0.345 ns |      - |         - |
| **Encode**      | **Memor(...)erant [26]** |  **40.66 ns** |  **0.564 ns** |  **0.500 ns** | **0.0047** |      **64 B** |
| Decode      | Memor(...)erant [26] |  44.33 ns |  0.350 ns |  0.310 ns | 0.0034 |      48 B |
| EncodeReuse | Memor(...)erant [26] |  25.83 ns |  0.267 ns |  0.250 ns |      - |         - |
| DecodeReuse | Memor(...)erant [26] |  31.40 ns |  0.388 ns |  0.363 ns |      - |         - |
| **Encode**      | **protobuf-net**         | **125.82 ns** |  **9.002 ns** |  **8.420 ns** | **0.0862** |    **1136 B** |
| Decode      | protobuf-net         | 214.71 ns |  1.709 ns |  1.515 ns | 0.0029 |      48 B |
| EncodeReuse | protobuf-net         |  65.62 ns |  0.589 ns |  0.522 ns |      - |         - |
| DecodeReuse | protobuf-net         | 203.03 ns |  1.647 ns |  1.541 ns |      - |         - |
| **Encode**      | **sproto**               | **182.69 ns** | **12.921 ns** | **11.454 ns** | **0.0214** |     **288 B** |
| Decode      | sproto               |  96.04 ns |  1.922 ns |  1.605 ns | 0.0210 |     280 B |
| EncodeReuse | sproto               |  99.98 ns |  3.784 ns |  3.540 ns |      - |         - |
| DecodeReuse | sproto               |  64.90 ns |  0.573 ns |  0.536 ns | 0.0026 |      40 B |
| **Encode**      | **sproto/packed**        | **311.37 ns** |  **9.142 ns** |  **7.634 ns** | **0.0273** |     **360 B** |
| Decode      | sproto/packed        | 212.31 ns |  2.817 ns |  2.498 ns | 0.0290 |     384 B |
| EncodeReuse | sproto/packed        | 229.46 ns |  6.103 ns |  5.709 ns | 0.0045 |      72 B |
| DecodeReuse | sproto/packed        | 178.69 ns |  6.658 ns |  6.228 ns | 0.0102 |     144 B |
