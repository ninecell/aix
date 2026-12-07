# Fuzz / robustness results

Each codec runs in its own child process, 6 children in parallel; the 'Max ms' column is order-of-magnitude only.
Outcome classes: exception type name = decoder threw; ok-same / ok-diff = decoder returned an object (same as / different from the sample); null = decoder returned null without throwing.

## Move:MemoryPack/Object  (29 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 29 | MemoryPackSerializationException=29 | 6.5 KB | 2.00 | 0/29 |
| bitflip | 10000 | ok-diff=9734, MemoryPackSerializationException=266 | 1.7 KB | 0.66 | 0/10000 |
| replace | 10000 | ok-diff=9632, MemoryPackSerializationException=327, ok-same=40, null=1 | 1.6 KB | 0.10 | 0/10000 |
| garbage | 10000 | MemoryPackSerializationException=9803, ok-diff=154, null=43 | 3.0 KB | 0.50 | 0/10000 |
| crafted | 77 | ok-diff=75, null=2 | 88 B | 0.00 | 0/77 |

## Move:MemoryPack/VersionTolerant  (35 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 35 | MemoryPackSerializationException=35 | 6.5 KB | 3.30 | 0/35 |
| bitflip | 10000 | ok-diff=8288, ok-same=1316, MemoryPackSerializationException=396 | 1.8 KB | 0.24 | 0/10000 |
| replace | 10000 | ok-diff=8047, ok-same=1639, MemoryPackSerializationException=301, OverflowException=13 | 1.8 KB | 0.48 | 0/10000 |
| garbage | 10000 | MemoryPackSerializationException=7839, OverflowException=1932, ok-diff=201, null=28 | 3.0 KB | 4.56 | 0/10000 |
| crafted | 95 | ok-diff=86, ok-same=5, null=2, OverflowException=2 | 1.3 KB | 0.02 | 0/95 |

## Move:Google.Protobuf  (30 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 30 | InvalidProtocolBufferException=24, ok-diff=6 | 1.9 KB | 0.53 | 0/30 |
| bitflip | 10000 | ok-diff=8642, InvalidProtocolBufferException=1358 | 3.2 KB | 2.04 | 0/10000 |
| replace | 10000 | ok-diff=6933, InvalidProtocolBufferException=3032, ok-same=35 | 3.5 KB | 3.15 | 0/10000 |
| garbage | 10000 | InvalidProtocolBufferException=9715, ok-diff=285 | 4.9 KB | 2.54 | 0/10000 |
| crafted | 80 | InvalidProtocolBufferException=67, ok-diff=13 | 3.2 KB | 0.01 | 0/80 |

## Move:protobuf-net  (30 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 30 | EndOfStreamException=24, ok-diff=6 | 6.2 KB | 4.08 | 0/30 |
| bitflip | 10000 | ok-diff=8416, ProtoException=1170, EndOfStreamException=290, OverflowException=124 | 2.3 KB | 3.09 | 0/10000 |
| replace | 10000 | ok-diff=6892, ProtoException=1990, EndOfStreamException=759, OverflowException=324, ok-same=35 | 3.9 KB | 6.09 | 0/10000 |
| garbage | 10000 | ProtoException=6788, EndOfStreamException=1939, OverflowException=1002, ok-diff=271 | 3.4 KB | 1.53 | 0/10000 |
| crafted | 80 | ProtoException=66, ok-diff=11, EndOfStreamException=2, OverflowException=1 | 2.1 KB | 0.28 | 0/80 |

## Move:sproto  (78 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 78 | IndexOutOfRangeException=66, Exception=12 | 5.2 KB | 3.10 | 0/78 |
| bitflip | 10000 | ok-diff=3637, Exception=3552, ok-same=2789, IndexOutOfRangeException=22 | 1.6 KB | 0.62 | 0/10000 |
| replace | 10000 | ok-diff=4122, Exception=3423, ok-same=2451, IndexOutOfRangeException=4 | 2.0 KB | 0.74 | 0/10000 |
| garbage | 10000 | Exception=9853, IndexOutOfRangeException=141, ok-diff=6 | 1.8 KB | 1.78 | 0/10000 |
| crafted | 224 | Exception=118, ok-diff=86, ok-same=20 | 1.2 KB | 0.02 | 0/224 |

## Move:sproto/packed  (44 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 44 | IndexOutOfRangeException=43, Exception=1 | 5.2 KB | 1.94 | 0/44 |
| bitflip | 10000 | ok-diff=5604, Exception=2324, IndexOutOfRangeException=1534, ok-same=538 | 1.7 KB | 0.61 | 0/10000 |
| replace | 10000 | ok-diff=6054, Exception=2863, IndexOutOfRangeException=909, ok-same=174 | 1.8 KB | 2.47 | 0/10000 |
| garbage | 10000 | IndexOutOfRangeException=7787, Exception=1732, ok-diff=481 | 1.8 KB | 1.76 | 0/10000 |
| crafted | 122 | Exception=88, IndexOutOfRangeException=20, ok-diff=14 | 1.3 KB | 0.05 | 0/122 |

## Move:sproto/fixed-int  (54 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 54 | IndexOutOfRangeException=42, Exception=12 | 5.2 KB | 3.04 | 0/54 |
| bitflip | 10000 | ok-diff=5855, Exception=4086, IndexOutOfRangeException=59 | 1.6 KB | 2.15 | 0/10000 |
| replace | 10000 | ok-diff=5979, Exception=3983, ok-same=32, IndexOutOfRangeException=6 | 1.8 KB | 0.41 | 0/10000 |
| garbage | 10000 | Exception=9796, IndexOutOfRangeException=198, ok-diff=6 | 1.8 KB | 2.36 | 0/10000 |
| crafted | 152 | Exception=99, ok-diff=53 | 1.2 KB | 0.05 | 0/152 |

## Move:sproto/fixed-int packed  (31 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 31 | IndexOutOfRangeException=30, Exception=1 | 5.2 KB | 2.05 | 0/31 |
| bitflip | 10000 | ok-diff=5866, Exception=2122, IndexOutOfRangeException=2012 | 1.7 KB | 1.17 | 0/10000 |
| replace | 10000 | ok-diff=5888, Exception=2473, IndexOutOfRangeException=1585, ok-same=54 | 2.5 KB | 4.54 | 0/10000 |
| garbage | 10000 | IndexOutOfRangeException=7958, Exception=1545, ok-diff=497 | 2.0 KB | 2.39 | 0/10000 |
| crafted | 83 | Exception=55, IndexOutOfRangeException=25, ok-diff=3 | 1.3 KB | 0.18 | 0/83 |

## Aoi:MemoryPack/Object  (1165 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 1165 | MemoryPackSerializationException=1165 | 6.5 KB | 3.33 | 0/1165 |
| bitflip | 10000 | ok-diff=9604, MemoryPackSerializationException=396 | 7.5 KB | 3.58 | 0/10000 |
| replace | 10000 | ok-diff=9565, MemoryPackSerializationException=389, ok-same=44, OverflowException=2 | 5.2 KB | 0.51 | 0/10000 |
| garbage | 10000 | MemoryPackSerializationException=9902, ok-diff=46, null=33, OverflowException=19 | 2.1 KB | 1.03 | 0/10000 |
| crafted | 1163 | ok-diff=996, MemoryPackSerializationException=163, null=2, OverflowException=2 | 2.9 KB | 0.45 | 0/1163 |

## Aoi:MemoryPack/VersionTolerant  (1408 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 1408 | MemoryPackSerializationException=1408 | 6.5 KB | 3.65 | 0/1408 |
| bitflip | 10000 | ok-diff=8030, ok-same=1302, MemoryPackSerializationException=518, OverflowException=150 | 7.5 KB | 0.61 | 0/10000 |
| replace | 10000 | ok-diff=7943, ok-same=1692, MemoryPackSerializationException=273, OverflowException=92 | 4.9 KB | 0.65 | 0/10000 |
| garbage | 10000 | OverflowException=7889, MemoryPackSerializationException=2026, ok-diff=46, null=39 | 3.0 KB | 0.95 | 0/10000 |
| crafted | 1406 | ok-diff=1092, MemoryPackSerializationException=154, OverflowException=91, ok-same=67, null=2 | 3.3 KB | 1.20 | 0/1406 |

## Aoi:MemoryPack/struct-array  (1125 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 1125 | MemoryPackSerializationException=1125 | 6.5 KB | 3.68 | 0/1125 |
| bitflip | 10000 | ok-diff=9959, MemoryPackSerializationException=41 | 3.0 KB | 1.56 | 0/10000 |
| replace | 10000 | ok-diff=9919, ok-same=48, MemoryPackSerializationException=31, OverflowException=2 | 3.0 KB | 4.53 | 0/10000 |
| garbage | 10000 | MemoryPackSerializationException=9907, ok-diff=41, null=36, OverflowException=16 | 2.1 KB | 0.79 | 0/10000 |
| crafted | 1122 | ok-diff=1118, null=2, MemoryPackSerializationException=2 | 1.1 KB | 0.63 | 0/1122 |

## Aoi:Google.Protobuf  (1147 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 1147 | InvalidProtocolBufferException=1107, ok-diff=40 | 5.8 KB | 1.46 | 0/1147 |
| bitflip | 10000 | ok-diff=8055, InvalidProtocolBufferException=1945 | 8.5 KB | 3.45 | 0/10000 |
| replace | 10000 | ok-diff=6096, InvalidProtocolBufferException=3867, ok-same=37 | 8.3 KB | 4.45 | 0/10000 |
| garbage | 10000 | InvalidProtocolBufferException=9990, ok-diff=10 | 6.4 KB | 0.84 | 0/10000 |
| crafted | 1145 | InvalidProtocolBufferException=996, ok-diff=149 | 7.4 KB | 0.26 | 0/1145 |

## Aoi:protobuf-net  (1147 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 1147 | EndOfStreamException=867, ProtoException=240, ok-diff=40 | 6.1 KB | 3.57 | 0/1147 |
| bitflip | 10000 | ok-diff=7824, ProtoException=1965, OverflowException=195, EndOfStreamException=16 | 5.0 KB | 2.89 | 0/10000 |
| replace | 10000 | ok-diff=5983, ProtoException=3520, OverflowException=357, EndOfStreamException=103, ok-same=37 | 5.2 KB | 1.89 | 0/10000 |
| garbage | 10000 | ProtoException=7638, OverflowException=1203, EndOfStreamException=1149, ok-diff=10 | 3.2 KB | 1.04 | 0/10000 |
| crafted | 1145 | ProtoException=934, ok-diff=146, OverflowException=61, EndOfStreamException=4 | 3.9 KB | 0.28 | 0/1145 |

## Aoi:sproto  (2696 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 2696 | Exception=2530, IndexOutOfRangeException=166 | 11.9 KB | 3.30 | 0/2696 |
| bitflip | 10000 | ok-diff=5209, Exception=3948, ok-same=832, IndexOutOfRangeException=11 | 12.3 KB | 2.57 | 0/10000 |
| replace | 10000 | ok-diff=5435, Exception=3834, ok-same=720, IndexOutOfRangeException=11 | 12.4 KB | 0.86 | 0/10000 |
| garbage | 10000 | Exception=9895, ok-diff=104, IndexOutOfRangeException=1 | 1.4 KB | 1.10 | 0/10000 |
| crafted | 1347 | Exception=728, ok-diff=585, ok-same=34 | 11.4 KB | 0.77 | 0/1347 |

## Aoi:sproto/packed  (1482 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 1482 | IndexOutOfRangeException=1166, Exception=316 | 14.5 KB | 2.67 | 0/1482 |
| bitflip | 10000 | ok-diff=5884, Exception=4053, IndexOutOfRangeException=63 | 15.0 KB | 4.13 | 0/10000 |
| replace | 10000 | ok-diff=6013, Exception=3896, IndexOutOfRangeException=51, ok-same=40 | 14.1 KB | 0.86 | 0/10000 |
| garbage | 10000 | IndexOutOfRangeException=4873, Exception=4816, ok-diff=311 | 8.5 KB | 0.57 | 0/10000 |
| crafted | 1479 | Exception=1319, ok-diff=150, IndexOutOfRangeException=10 | 14.0 KB | 0.55 | 0/1479 |

## Aoi:sproto/fixed-int  (2216 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 2216 | Exception=2050, IndexOutOfRangeException=166 | 11.9 KB | 4.41 | 0/2216 |
| bitflip | 10000 | ok-diff=5587, Exception=4393, IndexOutOfRangeException=20 | 12.6 KB | 3.67 | 0/10000 |
| replace | 10000 | ok-diff=5523, Exception=4436, ok-same=32, IndexOutOfRangeException=9 | 12.3 KB | 1.48 | 0/10000 |
| garbage | 10000 | Exception=9912, ok-diff=84, IndexOutOfRangeException=4 | 1.4 KB | 0.73 | 0/10000 |
| crafted | 1329 | Exception=910, ok-diff=419 | 11.4 KB | 0.32 | 0/1329 |

## Aoi:sproto/fixed-int packed  (1257 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 1257 | IndexOutOfRangeException=1001, Exception=256 | 14.0 KB | 2.65 | 0/1257 |
| bitflip | 10000 | ok-diff=5673, Exception=4285, IndexOutOfRangeException=42 | 14.5 KB | 3.99 | 0/10000 |
| replace | 10000 | ok-diff=5803, Exception=4134, ok-same=41, IndexOutOfRangeException=22 | 13.9 KB | 0.69 | 0/10000 |
| garbage | 10000 | IndexOutOfRangeException=4973, Exception=4722, ok-diff=305 | 12.6 KB | 2.06 | 0/10000 |
| crafted | 1254 | Exception=1187, ok-diff=58, IndexOutOfRangeException=9 | 13.5 KB | 1.34 | 0/1254 |

## Chat:MemoryPack/Object  (142 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 142 | MemoryPackSerializationException=142 | 6.5 KB | 2.49 | 0/142 |
| bitflip | 10000 | ok-diff=6501, MemoryPackSerializationException=3472, ok-same=27 | 2.1 KB | 2.88 | 0/10000 |
| replace | 10000 | MemoryPackSerializationException=6862, ok-diff=3034, ok-same=104 | 3.8 KB | 4.10 | 0/10000 |
| garbage | 10000 | MemoryPackSerializationException=9883, ok-diff=82, null=35 | 3.0 KB | 1.43 | 0/10000 |
| crafted | 416 | MemoryPackSerializationException=350, ok-diff=62, null=2, ok-same=2 | 2.0 KB | 0.54 | 0/416 |

## Chat:MemoryPack/VersionTolerant  (147 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 147 | MemoryPackSerializationException=147 | 6.5 KB | 2.27 | 0/147 |
| bitflip | 10000 | ok-diff=6251, MemoryPackSerializationException=3398, ok-same=339, OverflowException=12 | 2.1 KB | 0.84 | 0/10000 |
| replace | 10000 | MemoryPackSerializationException=6547, ok-diff=2978, ok-same=429, OverflowException=46 | 3.0 KB | 1.61 | 0/10000 |
| garbage | 10000 | OverflowException=4958, MemoryPackSerializationException=4935, ok-diff=70, null=37 | 3.5 KB | 2.12 | 0/10000 |
| crafted | 431 | MemoryPackSerializationException=350, ok-diff=73, ok-same=5, null=2, OverflowException=1 | 2.0 KB | 0.56 | 0/431 |

## Chat:Google.Protobuf  (122 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 122 | InvalidProtocolBufferException=117, ok-diff=5 | 2.8 KB | 1.44 | 0/122 |
| bitflip | 10000 | ok-diff=6645, InvalidProtocolBufferException=3355 | 6.2 KB | 3.89 | 0/10000 |
| replace | 10000 | InvalidProtocolBufferException=7721, ok-diff=2234, ok-same=45 | 5.0 KB | 2.79 | 0/10000 |
| garbage | 10000 | InvalidProtocolBufferException=9944, ok-diff=56 | 6.3 KB | 0.88 | 0/10000 |
| crafted | 356 | InvalidProtocolBufferException=351, ok-diff=5 | 2.8 KB | 0.07 | 0/356 |

## Chat:protobuf-net  (122 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 122 | EndOfStreamException=117, ok-diff=5 | 6.2 KB | 4.62 | 0/122 |
| bitflip | 10000 | ok-diff=9519, ProtoException=238, OverflowException=164, EndOfStreamException=79 | 2.3 KB | 1.38 | 0/10000 |
| replace | 10000 | ok-diff=9064, ProtoException=401, OverflowException=325, EndOfStreamException=165, ok-same=45 | 2.8 KB | 4.24 | 0/10000 |
| garbage | 10000 | ProtoException=7561, EndOfStreamException=1312, OverflowException=1056, ok-diff=50, InvalidOperationException=21 | 17.8 KB | 2.53 | 0/10000 |
| crafted | 356 | ok-diff=300, ProtoException=45, OverflowException=7, InvalidOperationException=4 | 2.4 KB | 0.40 | 0/356 |

## Chat:sproto  (141 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 141 | Exception=115, IndexOutOfRangeException=26 | 5.2 KB | 1.30 | 0/141 |
| bitflip | 10000 | ok-diff=8265, Exception=1387, ok-same=251, OverflowException=80, IndexOutOfRangeException=17 | 1.00 GB | 758.13 | 207/10000 |
| replace | 10000 | ok-diff=8409, Exception=1267, ok-same=234, OverflowException=87, IndexOutOfRangeException=3 | 1.94 GB | 933.04 | 198/10000 |
| garbage | 10000 | Exception=9936, IndexOutOfRangeException=59, ok-diff=4, OverflowException=1 | 1.54 GB | 228.62 | 3/10000 |
| crafted | 413 | ok-diff=329, Exception=61, OverflowException=17, ok-same=4, OutOfMemoryException=2 | 128.01 MB | 66.39 | 6/413 |

## Chat:sproto/packed  (130 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 130 | Exception=108, IndexOutOfRangeException=22 | 5.2 KB | 1.88 | 0/130 |
| bitflip | 10000 | ok-diff=8814, Exception=865, OverflowException=183, IndexOutOfRangeException=138 | 191.97 MB | 103.47 | 67/10000 |
| replace | 10000 | ok-diff=8812, Exception=978, OverflowException=108, IndexOutOfRangeException=67, ok-same=35 | 1.68 GB | 722.61 | 119/10000 |
| garbage | 10000 | IndexOutOfRangeException=7309, Exception=2202, ok-diff=471, OverflowException=18 | 1.91 GB | 526.81 | 29/10000 |
| crafted | 380 | ok-diff=293, Exception=79, IndexOutOfRangeException=5, OverflowException=3 | 768.9 KB | 0.29 | 0/380 |

## Bag:MemoryPack/Object  (2505 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 2505 | MemoryPackSerializationException=2505 | 7.4 KB | 2.27 | 0/2505 |
| bitflip | 10000 | ok-diff=9560, MemoryPackSerializationException=440 | 22.0 KB | 1.55 | 0/10000 |
| replace | 10000 | ok-diff=9556, MemoryPackSerializationException=406, ok-same=37, OverflowException=1 | 7.2 KB | 3.07 | 0/10000 |
| garbage | 10000 | MemoryPackSerializationException=9900, null=46, ok-diff=41, OverflowException=13 | 1.9 KB | 1.34 | 0/10000 |
| crafted | 1503 | ok-diff=1211, MemoryPackSerializationException=290, null=2 | 5.4 KB | 0.20 | 0/1503 |

## Bag:MemoryPack/VersionTolerant  (3008 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 3008 | MemoryPackSerializationException=3008 | 7.1 KB | 2.99 | 0/3008 |
| bitflip | 10000 | ok-diff=8337, ok-same=1251, MemoryPackSerializationException=356, OverflowException=56 | 22.0 KB | 1.20 | 0/10000 |
| replace | 10000 | ok-diff=8090, ok-same=1569, MemoryPackSerializationException=246, OverflowException=95 | 7.6 KB | 0.77 | 0/10000 |
| garbage | 10000 | OverflowException=8044, MemoryPackSerializationException=1871, null=44, ok-diff=41 | 2.4 KB | 1.04 | 0/10000 |
| crafted | 1503 | ok-diff=1121, MemoryPackSerializationException=293, OverflowException=87, null=2 | 5.5 KB | 0.38 | 0/1503 |

## Bag:Google.Protobuf  (1886 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 1886 | InvalidProtocolBufferException=1786, ok-diff=100 | 10.1 KB | 0.73 | 0/1886 |
| bitflip | 10000 | ok-diff=7108, InvalidProtocolBufferException=2892 | 12.7 KB | 2.55 | 0/10000 |
| replace | 10000 | InvalidProtocolBufferException=6258, ok-diff=3711, ok-same=31 | 12.9 KB | 2.05 | 0/10000 |
| garbage | 10000 | InvalidProtocolBufferException=9993, ok-diff=7 | 9.9 KB | 0.82 | 0/10000 |
| crafted | 1413 | InvalidProtocolBufferException=1221, ok-diff=192 | 11.7 KB | 0.41 | 0/1413 |

## Bag:protobuf-net  (1886 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 1886 | EndOfStreamException=1286, ProtoException=500, ok-diff=100 | 6.7 KB | 4.48 | 0/1886 |
| bitflip | 10000 | ok-diff=6990, ProtoException=2647, OverflowException=359, EndOfStreamException=4 | 7.1 KB | 2.66 | 0/10000 |
| replace | 10000 | ProtoException=5968, ok-diff=3624, OverflowException=310, EndOfStreamException=67, ok-same=31 | 6.9 KB | 1.22 | 0/10000 |
| garbage | 10000 | ProtoException=7625, OverflowException=1234, EndOfStreamException=1134, ok-diff=7 | 3.2 KB | 1.05 | 0/10000 |
| crafted | 1413 | ProtoException=1124, OverflowException=166, ok-diff=122, EndOfStreamException=1 | 6.1 KB | 0.92 | 0/1413 |

## Bag:sproto  (2936 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 2936 | Exception=2530, IndexOutOfRangeException=406 | 26.2 KB | 4.63 | 0/2936 |
| bitflip | 10000 | ok-diff=5868, Exception=4125, IndexOutOfRangeException=7 | 26.6 KB | 5.39 | 0/10000 |
| replace | 10000 | ok-diff=5759, Exception=4189, ok-same=41, IndexOutOfRangeException=11 | 26.1 KB | 1.02 | 0/10000 |
| garbage | 10000 | Exception=9885, ok-diff=114, IndexOutOfRangeException=1 | 968 B | 1.16 | 0/10000 |
| crafted | 1467 | Exception=982, ok-diff=484, IndexOutOfRangeException=1 | 25.8 KB | 0.28 | 0/1467 |

## Bag:sproto/packed  (1786 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 1786 | IndexOutOfRangeException=1520, Exception=266 | 29.0 KB | 3.18 | 0/1786 |
| bitflip | 10000 | ok-diff=5993, Exception=3990, IndexOutOfRangeException=17 | 29.5 KB | 7.01 | 0/10000 |
| replace | 10000 | ok-diff=6000, Exception=3928, ok-same=51, IndexOutOfRangeException=21 | 28.6 KB | 4.14 | 0/10000 |
| garbage | 10000 | Exception=4943, IndexOutOfRangeException=4761, ok-diff=296 | 8.5 KB | 0.78 | 0/10000 |
| crafted | 1338 | Exception=1208, ok-diff=127, IndexOutOfRangeException=3 | 28.5 KB | 0.51 | 0/1338 |

## Rank:MemoryPack/Object  (1621 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 1621 | MemoryPackSerializationException=1621 | 6.5 KB | 3.11 | 0/1621 |
| bitflip | 10000 | ok-diff=7040, MemoryPackSerializationException=2887, ok-same=72, OverflowException=1 | 12.2 KB | 4.07 | 0/10000 |
| replace | 10000 | ok-diff=5954, MemoryPackSerializationException=3858, ok-same=184, OverflowException=4 | 9.2 KB | 0.88 | 0/10000 |
| garbage | 10000 | MemoryPackSerializationException=9905, null=42, ok-diff=35, OverflowException=18 | 2.1 KB | 0.59 | 0/10000 |
| crafted | 1215 | MemoryPackSerializationException=709, ok-diff=488, ok-same=14, null=2, OverflowException=2 | 8.1 KB | 0.70 | 0/1215 |

## Rank:MemoryPack/VersionTolerant  (1824 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 1824 | MemoryPackSerializationException=1824 | 6.5 KB | 1.69 | 0/1824 |
| bitflip | 10000 | ok-diff=6271, MemoryPackSerializationException=2679, ok-same=989, OverflowException=61 | 12.2 KB | 2.15 | 0/10000 |
| replace | 10000 | ok-diff=5331, MemoryPackSerializationException=3306, ok-same=1272, OverflowException=91 | 11.2 KB | 1.94 | 0/10000 |
| garbage | 10000 | OverflowException=7973, MemoryPackSerializationException=1959, ok-diff=35, null=33 | 3.0 KB | 0.88 | 0/10000 |
| crafted | 1367 | MemoryPackSerializationException=692, ok-diff=577, OverflowException=74, ok-same=22, null=2 | 8.1 KB | 0.43 | 0/1367 |

## Rank:Google.Protobuf  (1016 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 1016 | InvalidProtocolBufferException=966, ok-diff=50 | 7.8 KB | 1.37 | 0/1016 |
| bitflip | 10000 | ok-diff=6476, InvalidProtocolBufferException=3524 | 9.0 KB | 1.96 | 0/10000 |
| replace | 10000 | InvalidProtocolBufferException=6883, ok-diff=3079, ok-same=38 | 9.1 KB | 1.95 | 0/10000 |
| garbage | 10000 | InvalidProtocolBufferException=9996, ok-diff=4 | 8.0 KB | 1.07 | 0/10000 |
| crafted | 1520 | InvalidProtocolBufferException=1435, ok-diff=85 | 7.6 KB | 0.59 | 0/1520 |

## Rank:protobuf-net  (1016 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 1016 | EndOfStreamException=766, ProtoException=200, ok-diff=50 | 6.5 KB | 3.71 | 0/1016 |
| bitflip | 10000 | ok-diff=7212, ProtoException=2453, OverflowException=268, EndOfStreamException=67 | 19.7 KB | 3.22 | 0/10000 |
| replace | 10000 | ok-diff=5336, ProtoException=4041, OverflowException=379, EndOfStreamException=204, ok-same=38, InvalidOperationException=2 | 6.9 KB | 1.21 | 0/10000 |
| garbage | 10000 | ProtoException=7644, OverflowException=1215, EndOfStreamException=1136, ok-diff=4, InvalidOperationException=1 | 3.3 KB | 0.73 | 0/10000 |
| crafted | 1520 | ProtoException=1036, ok-diff=364, OverflowException=63, InvalidOperationException=56, EndOfStreamException=1 | 5.9 KB | 0.74 | 0/1520 |

## Rank:sproto  (1674 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 1674 | Exception=1468, IndexOutOfRangeException=206 | 16.8 KB | 3.00 | 0/1674 |
| bitflip | 10000 | ok-diff=5297, Exception=4038, ok-same=568, OverflowException=73, IndexOutOfRangeException=24 | 1.83 GB | 1171.93 | 441/10000 |
| replace | 10000 | ok-diff=5367, Exception=4035, ok-same=445, OverflowException=141, IndexOutOfRangeException=12 | 1.98 GB | 755.42 | 430/10000 |
| garbage | 10000 | Exception=9937, ok-diff=59, IndexOutOfRangeException=4 | 968 B | 0.46 | 0/10000 |
| crafted | 1254 | Exception=712, ok-diff=429, OverflowException=100, OutOfMemoryException=11, IndexOutOfRangeException=2 | 128.01 MB | 51.94 | 54/1254 |

## Rank:sproto/packed  (1047 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 1047 | IndexOutOfRangeException=799, Exception=248 | 18.4 KB | 1.75 | 0/1047 |
| bitflip | 10000 | ok-diff=6014, Exception=3690, OverflowException=195, IndexOutOfRangeException=101 | 1.98 GB | 917.58 | 361/10000 |
| replace | 10000 | ok-diff=6057, Exception=3627, OverflowException=194, IndexOutOfRangeException=86, ok-same=36 | 1.99 GB | 909.34 | 331/10000 |
| garbage | 10000 | IndexOutOfRangeException=4992, Exception=4702, ok-diff=306 | 4.7 KB | 0.39 | 0/10000 |
| crafted | 1044 | Exception=889, ok-diff=139, IndexOutOfRangeException=13, OverflowException=3 | 18.0 KB | 0.24 | 0/1044 |

## Map:MemoryPack/Object  (4101 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 4101 | MemoryPackSerializationException=4101 | 6.5 KB | 2.20 | 0/4101 |
| bitflip | 10000 | ok-diff=9987, MemoryPackSerializationException=12, OverflowException=1 | 4.1 KB | 1.29 | 0/10000 |
| replace | 10000 | ok-diff=9948, ok-same=40, MemoryPackSerializationException=12 | 4.1 KB | 0.57 | 0/10000 |
| garbage | 10000 | MemoryPackSerializationException=9897, ok-diff=50, null=38, OverflowException=15 | 2.1 KB | 2.68 | 0/10000 |
| crafted | 1425 | ok-diff=1423, null=2 | 4.1 KB | 0.02 | 0/1425 |

## Map:MemoryPack/VersionTolerant  (4104 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 4104 | MemoryPackSerializationException=4104 | 6.5 KB | 3.82 | 0/4104 |
| bitflip | 10000 | ok-diff=9980, MemoryPackSerializationException=17, ok-same=3 | 4.4 KB | 2.56 | 0/10000 |
| replace | 10000 | ok-diff=9947, ok-same=41, MemoryPackSerializationException=12 | 4.1 KB | 0.46 | 0/10000 |
| garbage | 10000 | OverflowException=7533, MemoryPackSerializationException=2385, ok-diff=46, null=36 | 3.0 KB | 0.73 | 0/10000 |
| crafted | 1368 | ok-diff=1366, null=2 | 4.1 KB | 0.06 | 0/1368 |

## Map:Google.Protobuf  (2810 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 2810 | InvalidProtocolBufferException=2809, ok-diff=1 | 12.9 KB | 6.34 | 0/2810 |
| bitflip | 10000 | ok-diff=9991, InvalidProtocolBufferException=9 | 16.4 KB | 6.42 | 0/10000 |
| replace | 10000 | ok-diff=9943, ok-same=46, InvalidProtocolBufferException=11 | 16.7 KB | 3.71 | 0/10000 |
| garbage | 10000 | InvalidProtocolBufferException=9991, ok-diff=9 | 18.3 KB | 1.78 | 0/10000 |
| crafted | 1404 | ok-diff=1401, InvalidProtocolBufferException=3 | 16.6 KB | 0.32 | 0/1404 |

## Map:protobuf-net  (2810 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 2810 | EndOfStreamException=2809, ok-diff=1 | 6.1 KB | 6.62 | 0/2810 |
| bitflip | 10000 | ok-diff=9660, OverflowException=331, InvalidOperationException=4, EndOfStreamException=3, ProtoException=2 | 12.1 KB | 5.97 | 0/10000 |
| replace | 10000 | ok-diff=8621, OverflowException=1322, ok-same=46, ProtoException=6, InvalidOperationException=3, EndOfStreamException=2 | 4.1 KB | 3.56 | 0/10000 |
| garbage | 10000 | ProtoException=7553, OverflowException=1353, EndOfStreamException=1079, ok-diff=8, InvalidOperationException=7 | 3.1 KB | 1.62 | 0/10000 |
| crafted | 1404 | ok-diff=817, OverflowException=584, ProtoException=3 | 4.1 KB | 0.56 | 0/1404 |

## Map:sproto  (4105 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 4105 | IndexOutOfRangeException=4103, Exception=2 | 18.8 KB | 2.69 | 0/4105 |
| bitflip | 10000 | ok-diff=9978, Exception=12, IndexOutOfRangeException=10 | 17.5 KB | 5.01 | 0/10000 |
| replace | 10000 | ok-diff=9942, ok-same=41, Exception=12, IndexOutOfRangeException=5 | 17.1 KB | 0.60 | 0/10000 |
| garbage | 10000 | Exception=9846, ok-diff=152, IndexOutOfRangeException=2 | 968 B | 0.51 | 0/10000 |
| crafted | 1368 | ok-diff=1366, Exception=2 | 16.7 KB | 0.69 | 0/1368 |

## Map:sproto/packed  (2556 B)  child: **ok**, result file: **complete**

| Phase | Probes | Outcome (class = count) | Max alloc | Max ms | >1MB |
|---|---:|---|---:|---:|---:|
| truncate | 2556 | IndexOutOfRangeException=2556 | 22.4 KB | 6.28 | 0/2556 |
| bitflip | 10000 | ok-diff=9659, IndexOutOfRangeException=332, Exception=9 | 37.5 KB | 3.81 | 0/10000 |
| replace | 10000 | ok-diff=9616, IndexOutOfRangeException=325, ok-same=43, Exception=16 | 37.2 KB | 0.65 | 0/10000 |
| garbage | 10000 | Exception=4980, IndexOutOfRangeException=4700, ok-diff=320 | 16.5 KB | 1.57 | 0/10000 |
| crafted | 1533 | ok-diff=693, Exception=570, IndexOutOfRangeException=270 | 21.2 KB | 0.23 | 0/1533 |

## Red flags

- Move:MemoryPack/Object / replace: 1 probes returned null instead of throwing (caller sees a null object)
- Move:MemoryPack/Object / garbage: 43 probes returned null instead of throwing (caller sees a null object)
- Move:MemoryPack/Object / crafted: 2 probes returned null instead of throwing (caller sees a null object)
- Move:MemoryPack/VersionTolerant / garbage: 28 probes returned null instead of throwing (caller sees a null object)
- Move:MemoryPack/VersionTolerant / crafted: 2 probes returned null instead of throwing (caller sees a null object)
- Aoi:MemoryPack/Object / garbage: 33 probes returned null instead of throwing (caller sees a null object)
- Aoi:MemoryPack/Object / crafted: 2 probes returned null instead of throwing (caller sees a null object)
- Aoi:MemoryPack/VersionTolerant / garbage: 39 probes returned null instead of throwing (caller sees a null object)
- Aoi:MemoryPack/VersionTolerant / crafted: 2 probes returned null instead of throwing (caller sees a null object)
- Aoi:MemoryPack/struct-array / garbage: 36 probes returned null instead of throwing (caller sees a null object)
- Aoi:MemoryPack/struct-array / crafted: 2 probes returned null instead of throwing (caller sees a null object)
- Chat:MemoryPack/Object / garbage: 35 probes returned null instead of throwing (caller sees a null object)
- Chat:MemoryPack/Object / crafted: 2 probes returned null instead of throwing (caller sees a null object)
- Chat:MemoryPack/VersionTolerant / garbage: 37 probes returned null instead of throwing (caller sees a null object)
- Chat:MemoryPack/VersionTolerant / crafted: 2 probes returned null instead of throwing (caller sees a null object)
- Chat:sproto / bitflip: 207/10000 probes allocated >1MB, max 1.00 GB at 'bit 23'; max 758.1 ms at 'bit 39'
- Chat:sproto / replace: 198/10000 probes allocated >1MB, max 1.94 GB at 'byte 39'; max 933.0 ms at 'byte 39'
- Chat:sproto / garbage: 3/10000 probes allocated >1MB, max 1.54 GB at 'garbage 260'; max 228.6 ms at 'garbage 260'
- Chat:sproto / crafted: dangerous exception type: OutOfMemoryException
- Chat:sproto / crafted: 6/413 probes allocated >1MB, max 128.01 MB at 'varint-2G@19'; max 66.4 ms at 'varint-2G@19'
- Chat:sproto/packed / bitflip: 67/10000 probes allocated >1MB, max 191.97 MB at 'bit 12'; max 103.5 ms at 'bit 12'
- Chat:sproto/packed / replace: 119/10000 probes allocated >1MB, max 1.68 GB at 'byte 10'; max 722.6 ms at 'byte 21'
- Chat:sproto/packed / garbage: 29/10000 probes allocated >1MB, max 1.91 GB at 'garbage 241'; max 526.8 ms at 'garbage 214'
- Bag:MemoryPack/Object / garbage: 46 probes returned null instead of throwing (caller sees a null object)
- Bag:MemoryPack/Object / crafted: 2 probes returned null instead of throwing (caller sees a null object)
- Bag:MemoryPack/VersionTolerant / garbage: 44 probes returned null instead of throwing (caller sees a null object)
- Bag:MemoryPack/VersionTolerant / crafted: 2 probes returned null instead of throwing (caller sees a null object)
- Rank:MemoryPack/Object / garbage: 42 probes returned null instead of throwing (caller sees a null object)
- Rank:MemoryPack/Object / crafted: 2 probes returned null instead of throwing (caller sees a null object)
- Rank:MemoryPack/VersionTolerant / garbage: 33 probes returned null instead of throwing (caller sees a null object)
- Rank:MemoryPack/VersionTolerant / crafted: 2 probes returned null instead of throwing (caller sees a null object)
- Rank:sproto / bitflip: 441/10000 probes allocated >1MB, max 1.83 GB at 'bit 679'; max 1171.9 ms at 'bit 281'
- Rank:sproto / replace: 430/10000 probes allocated >1MB, max 1.98 GB at 'byte 592'; max 755.4 ms at 'byte 57'
- Rank:sproto / crafted: dangerous exception type: OutOfMemoryException
- Rank:sproto / crafted: 54/1254 probes allocated >1MB, max 128.01 MB at 'varint-2G@1556'; max 51.9 ms at 'varint-2G@152'
- Rank:sproto/packed / bitflip: 361/10000 probes allocated >1MB, max 1.98 GB at 'bit 735'; max 917.6 ms at 'bit 383'
- Rank:sproto/packed / replace: 331/10000 probes allocated >1MB, max 1.99 GB at 'byte 108'; max 909.3 ms at 'byte 427'
- Map:MemoryPack/Object / garbage: 38 probes returned null instead of throwing (caller sees a null object)
- Map:MemoryPack/Object / crafted: 2 probes returned null instead of throwing (caller sees a null object)
- Map:MemoryPack/VersionTolerant / garbage: 36 probes returned null instead of throwing (caller sees a null object)
- Map:MemoryPack/VersionTolerant / crafted: 2 probes returned null instead of throwing (caller sees a null object)

