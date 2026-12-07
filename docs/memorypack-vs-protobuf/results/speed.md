# Speed Results

Mean time per operation; "(xN)" = relative to MemoryPack/Object in the same shape and method (smaller is better).
Encode/Decode = plain API, new buffers and objects every call. EncodeReuse/DecodeReuse = the lowest-allocation call each library offers (reused write buffer / reused target object); what is actually reused differs per library, so compare the Reuse columns within one library only (details in README.md).
BenchmarkDotNet, InProcessEmit toolchain.

## Move

| Codec | Encode | Decode | EncodeReuse | DecodeReuse |
|---|---:|---:|---:|---:|
| MemoryPack/Object | 18.1 ns (x1.00) | 26.8 ns (x1.00) | 19.6 ns (x1.00) | 18.4 ns (x1.00) |
| MemoryPack/VersionTolerant | 40.7 ns (x2.25) | 44.3 ns (x1.66) | 25.8 ns (x1.32) | 31.4 ns (x1.70) |
| Google.Protobuf | 31.6 ns (x1.75) | 65.6 ns (x2.45) | 15.5 ns (x0.79) | 44.2 ns (x2.40) |
| protobuf-net | 125.8 ns (x6.95) | 214.7 ns (x8.03) | 65.6 ns (x3.35) | 203.0 ns (x11.02) |
| sproto | 182.7 ns (x10.09) | 96.0 ns (x3.59) | 100.0 ns (x5.11) | 64.9 ns (x3.52) |
| sproto/packed | 311.4 ns (x17.20) | 212.3 ns (x7.94) | 229.5 ns (x11.73) | 178.7 ns (x9.70) |

Allocated bytes per operation:

| Codec | Encode | Decode | EncodeReuse | DecodeReuse |
|---|---:|---:|---:|---:|
| MemoryPack/Object | 56 B | 48 B | 0 B | 0 B |
| MemoryPack/VersionTolerant | 64 B | 48 B | 0 B | 0 B |
| Google.Protobuf | 120 B | 224 B | 0 B | 168 B |
| protobuf-net | 1.11 KB | 48 B | 0 B | 0 B |
| sproto | 288 B | 280 B | 0 B | 40 B |
| sproto/packed | 360 B | 384 B | 72 B | 144 B |

## Aoi

| Codec | Encode | Decode | EncodeReuse | DecodeReuse |
|---|---:|---:|---:|---:|
| MemoryPack/Object | 346.0 ns (x1.00) | 512.4 ns (x1.00) | 216.5 ns (x1.00) | 405.1 ns (x1.00) |
| MemoryPack/VersionTolerant | 662.9 ns (x1.92) | 1.29 us (x2.51) | 589.3 ns (x2.72) | 979.6 ns (x2.42) |
| MemoryPack/struct-array | 164.4 ns (x0.48) | 168.6 ns (x0.33) | 62.3 ns (x0.29) | 39.4 ns (x0.10) |
| Google.Protobuf | 1.20 us (x3.46) | 1.85 us (x3.61) | 1.01 us (x4.67) | 1.56 us (x3.85) |
| protobuf-net | 6.53 us (x18.88) | 3.81 us (x7.44) | 5.93 us (x27.39) | 3.76 us (x9.28) |
| sproto | 11.32 us (x32.72) | 5.61 us (x10.94) | 5.73 us (x26.49) | 6.12 us (x15.11) |
| sproto/packed | 17.28 us (x49.93) | 10.89 us (x21.26) | 11.72 us (x54.15) | 11.16 us (x27.54) |

Allocated bytes per operation:

| Codec | Encode | Decode | EncodeReuse | DecodeReuse |
|---|---:|---:|---:|---:|
| MemoryPack/Object | 1.16 KB | 2.23 KB | 0 B | 0 B |
| MemoryPack/VersionTolerant | 1.40 KB | 2.23 KB | 0 B | 0 B |
| MemoryPack/struct-array | 1.13 KB | 1.14 KB | 0 B | 0 B |
| Google.Protobuf | 1.21 KB | 3.45 KB | 0 B | 2.35 KB |
| protobuf-net | 9.86 KB | 2.23 KB | 5.63 KB | 2.21 KB |
| sproto | 10.73 KB | 10.77 KB | 32 B | 10.57 KB |
| sproto/packed | 12.21 KB | 13.42 KB | 1.51 KB | 13.23 KB |

## Chat

| Codec | Encode | Decode | EncodeReuse | DecodeReuse |
|---|---:|---:|---:|---:|
| MemoryPack/Object | 71.6 ns (x1.00) | 84.2 ns (x1.00) | 58.4 ns (x1.00) | 72.4 ns (x1.00) |
| MemoryPack/VersionTolerant | 83.4 ns (x1.16) | 96.5 ns (x1.15) | 70.5 ns (x1.21) | 81.0 ns (x1.12) |
| Google.Protobuf | 85.9 ns (x1.20) | 143.9 ns (x1.71) | 63.8 ns (x1.09) | 118.8 ns (x1.64) |
| protobuf-net | 178.9 ns (x2.50) | 301.2 ns (x3.58) | 108.1 ns (x1.85) | 298.6 ns (x4.12) |
| sproto | 352.5 ns (x4.93) | 198.9 ns (x2.36) | 186.7 ns (x3.20) | 168.1 ns (x2.32) |
| sproto/packed | 665.3 ns (x9.30) | 279.3 ns (x3.32) | 494.8 ns (x8.48) | 246.6 ns (x3.41) |

Allocated bytes per operation:

| Codec | Encode | Decode | EncodeReuse | DecodeReuse |
|---|---:|---:|---:|---:|
| MemoryPack/Object | 168 B | 184 B | 0 B | 128 B |
| MemoryPack/VersionTolerant | 176 B | 184 B | 0 B | 128 B |
| Google.Protobuf | 216 B | 360 B | 0 B | 296 B |
| protobuf-net | 1.20 KB | 184 B | 0 B | 128 B |
| sproto | 792 B | 560 B | 160 B | 328 B |
| sproto/packed | 952 B | 728 B | 320 B | 496 B |

## Bag

| Codec | Encode | Decode | EncodeReuse | DecodeReuse |
|---|---:|---:|---:|---:|
| MemoryPack/Object | 447.8 ns (x1.00) | 681.7 ns (x1.00) | 358.2 ns (x1.00) | 686.4 ns (x1.00) |
| MemoryPack/VersionTolerant | 982.5 ns (x2.19) | 1.86 us (x2.73) | 861.5 ns (x2.41) | 1.49 us (x2.17) |
| Google.Protobuf | 2.15 us (x4.80) | 3.06 us (x4.48) | 1.89 us (x5.27) | 2.57 us (x3.75) |
| protobuf-net | 8.79 us (x19.64) | 5.85 us (x8.58) | 8.50 us (x23.73) | 5.85 us (x8.52) |
| sproto | 8.52 us (x19.04) | 6.29 us (x9.22) | 4.65 us (x12.99) | 6.56 us (x9.56) |
| sproto/packed | 12.99 us (x29.00) | 10.21 us (x14.98) | 9.28 us (x25.91) | 10.41 us (x15.17) |

Allocated bytes per operation:

| Codec | Encode | Decode | EncodeReuse | DecodeReuse |
|---|---:|---:|---:|---:|
| MemoryPack/Object | 2.48 KB | 4.73 KB | 0 B | 0 B |
| MemoryPack/VersionTolerant | 2.96 KB | 4.73 KB | 0 B | 0 B |
| Google.Protobuf | 1.93 KB | 6.97 KB | 0 B | 4.85 KB |
| protobuf-net | 17.55 KB | 4.73 KB | 12.61 KB | 4.71 KB |
| sproto | 10.97 KB | 25.07 KB | 32 B | 24.88 KB |
| sproto/packed | 12.74 KB | 27.96 KB | 1.80 KB | 27.77 KB |

## Rank

| Codec | Encode | Decode | EncodeReuse | DecodeReuse |
|---|---:|---:|---:|---:|
| MemoryPack/Object | 528.2 ns (x1.00) | 871.2 ns (x1.00) | 448.8 ns (x1.00) | 811.5 ns (x1.00) |
| MemoryPack/VersionTolerant | 927.4 ns (x1.76) | 1.34 us (x1.53) | 831.0 ns (x1.85) | 1.17 us (x1.44) |
| Google.Protobuf | 1.42 us (x2.69) | 2.02 us (x2.32) | 1.33 us (x2.96) | 1.74 us (x2.15) |
| protobuf-net | 4.08 us (x7.73) | 3.48 us (x4.00) | 3.98 us (x8.88) | 3.47 us (x4.28) |
| sproto | 4.88 us (x9.23) | 3.77 us (x4.32) | 2.97 us (x6.61) | 3.77 us (x4.64) |
| sproto/packed | 7.61 us (x14.41) | 5.97 us (x6.86) | 5.60 us (x12.47) | 5.98 us (x7.37) |

Allocated bytes per operation:

| Codec | Encode | Decode | EncodeReuse | DecodeReuse |
|---|---:|---:|---:|---:|
| MemoryPack/Object | 1.61 KB | 4.13 KB | 0 B | 1.74 KB |
| MemoryPack/VersionTolerant | 1.80 KB | 4.13 KB | 0 B | 1.74 KB |
| Google.Protobuf | 1.08 KB | 5.34 KB | 0 B | 4.25 KB |
| protobuf-net | 7.70 KB | 4.13 KB | 5.63 KB | 4.11 KB |
| sproto | 7.39 KB | 15.74 KB | 1.70 KB | 15.55 KB |
| sproto/packed | 8.44 KB | 17.41 KB | 2.75 KB | 17.21 KB |

## Map

| Codec | Encode | Decode | EncodeReuse | DecodeReuse |
|---|---:|---:|---:|---:|
| MemoryPack/Object | 178.3 ns (x1.00) | 193.0 ns (x1.00) | 72.4 ns (x1.00) | 43.3 ns (x1.00) |
| MemoryPack/VersionTolerant | 177.7 ns (x1.00) | 198.1 ns (x1.03) | 68.5 ns (x0.95) | 48.6 ns (x1.12) |
| Google.Protobuf | 7.79 us (x43.70) | 4.40 us (x22.80) | 6.99 us (x96.49) | 3.13 us (x72.21) |
| protobuf-net | 6.27 us (x35.18) | 6.45 us (x33.43) | 5.65 us (x77.98) | 6.20 us (x142.98) |
| sproto | 9.59 us (x53.78) | 3.17 us (x16.44) | 3.49 us (x48.17) | 3.10 us (x71.64) |
| sproto/packed | 16.13 us (x90.44) | 8.66 us (x44.88) | 9.40 us (x129.81) | 8.67 us (x199.93) |

Allocated bytes per operation:

| Codec | Encode | Decode | EncodeReuse | DecodeReuse |
|---|---:|---:|---:|---:|
| MemoryPack/Object | 4.03 KB | 4.05 KB | 0 B | 0 B |
| MemoryPack/VersionTolerant | 4.03 KB | 4.05 KB | 0 B | 0 B |
| Google.Protobuf | 2.84 KB | 8.38 KB | 0 B | 168 B |
| protobuf-net | 9.88 KB | 4.05 KB | 0 B | 4.02 KB |
| sproto | 20.11 KB | 16.45 KB | 0 B | 16.25 KB |
| sproto/packed | 22.63 KB | 20.49 KB | 2.52 KB | 20.29 KB |
