# Payload size in bytes (same sample data, no framing header)

## Move  (sample: one move packet: id + 3 coords + yaw + seq)

| Codec | Bytes | vs smallest |
|---|---:|---:|
| MemoryPack/Object | 29 | 1.00x (+0) |
| Google.Protobuf | 30 | 1.03x (+1) |
| protobuf-net | 30 | 1.03x (+1) |
| sproto/fixed-int packed | 31 | 1.07x (+2) |
| MemoryPack/VersionTolerant | 35 | 1.21x (+6) |
| sproto/packed | 44 | 1.52x (+15) |
| sproto/fixed-int | 54 | 1.86x (+25) |
| sproto | 78 | 2.69x (+49) |

## Aoi  (sample: 40 entities: id/type/x/y/z/hp each)

| Codec | Bytes | vs smallest |
|---|---:|---:|
| MemoryPack/struct-array | 1125 | 1.00x (+0) |
| Google.Protobuf | 1147 | 1.02x (+22) |
| protobuf-net | 1147 | 1.02x (+22) |
| MemoryPack/Object | 1165 | 1.04x (+40) |
| sproto/fixed-int packed | 1257 | 1.12x (+132) |
| MemoryPack/VersionTolerant | 1408 | 1.25x (+283) |
| sproto/packed | 1482 | 1.32x (+357) |
| sproto/fixed-int | 2216 | 1.97x (+1091) |
| sproto | 2696 | 2.40x (+1571) |

## Chat  (sample: uid + 4-char CJK name + 37-char mixed text (93 bytes) + time + channel)

| Codec | Bytes | vs smallest |
|---|---:|---:|
| Google.Protobuf | 122 | 1.00x (+0) |
| protobuf-net | 122 | 1.00x (+0) |
| sproto/packed | 130 | 1.07x (+8) |
| sproto | 141 | 1.16x (+19) |
| MemoryPack/Object | 142 | 1.16x (+20) |
| MemoryPack/VersionTolerant | 147 | 1.20x (+25) |

## Bag  (sample: 100 items: uid/cfg/count/level/quality)

| Codec | Bytes | vs smallest |
|---|---:|---:|
| sproto/packed | 1786 | 1.00x (+0) |
| Google.Protobuf | 1886 | 1.06x (+100) |
| protobuf-net | 1886 | 1.06x (+100) |
| MemoryPack/Object | 2505 | 1.40x (+719) |
| sproto | 2936 | 1.64x (+1150) |
| MemoryPack/VersionTolerant | 3008 | 1.68x (+1222) |

## Rank  (sample: 50 entries: rank/name/score/avatar)

| Codec | Bytes | vs smallest |
|---|---:|---:|
| Google.Protobuf | 1016 | 1.00x (+0) |
| protobuf-net | 1016 | 1.00x (+0) |
| sproto/packed | 1047 | 1.03x (+31) |
| MemoryPack/Object | 1621 | 1.60x (+605) |
| sproto | 1674 | 1.65x (+658) |
| MemoryPack/VersionTolerant | 1824 | 1.80x (+808) |

## Map  (sample: 1024 int tiles, values 0..65535)

| Codec | Bytes | vs smallest |
|---|---:|---:|
| sproto/packed | 2556 | 1.00x (+0) |
| Google.Protobuf | 2810 | 1.10x (+254) |
| protobuf-net | 2810 | 1.10x (+254) |
| MemoryPack/Object | 4101 | 1.60x (+1545) |
| MemoryPack/VersionTolerant | 4104 | 1.61x (+1548) |
| sproto | 4105 | 1.61x (+1549) |

