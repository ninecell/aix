# Version compatibility: one field added to Move, each side decodes with its own type

Same sample as the other reports. The verdict looks at the six original fields (id/x/y/z/yaw/seq) only:
- ok: decode succeeded and all six original fields are correct (the new field is dropped by the old type / default 0 in the new type)
- SILENT CORRUPTION: decode succeeded but at least one original field is wrong; the receiver keeps running on bad data
- throws X: decode threw; the receiver can see it

## Append a field at the end

The new field takes a new field number in by-number formats and a new last slot in by-position formats; existing fields keep their number/position.

| Format | Bytes old / with new field | old bytes -> new type | new bytes -> old type |
|---|---|---|---|
| MemoryPack/Object | 29 / 33 | ok | **throws MemoryPackSerializationException** `SerBench.Formats.MpMove property count is 6 but binary's header maked as 7, can't deserialize about versioning.` |
| MemoryPack/VersionTolerant | 35 / 40 | ok | ok |
| MemoryPack/VT+Explicit order | 35 / 40 | ok | ok |
| Google.Protobuf | 30 / 32 | ok | ok |
| protobuf-net | 30 / 32 | ok | ok |
| sproto | 78 / 80 | ok | ok |

## Insert a field in the middle

By-number formats (protobuf, sproto, MemoryPack explicit order): the new field takes a new number and it does not matter where it is declared. By-position formats (MemoryPack object, sequential): the fields after the inserted one move by one slot.

| Format | Bytes old / with new field | old bytes -> new type | new bytes -> old type |
|---|---|---|---|
| MemoryPack/Object | 29 / 33 | **SILENT CORRUPTION** `decoded id=1094885516 x=1193.2699 y=831.9784 z=6.1546335 yaw=7.67123E-40 seq=0` | **throws MemoryPackSerializationException** `SerBench.Formats.MpMove property count is 6 but binary's header maked as 7, can't deserialize about versioning.` |
| MemoryPack/VersionTolerant | 35 / 40 | **SILENT CORRUPTION** `decoded id=1094885516 x=1193.2699 y=831.9784 z=6.1546335 yaw=7.67123E-40 seq=0` | **SILENT CORRUPTION** `decoded id=1094885516 x=1193.2699 y=831.9784 z=1.5 yaw=2341.3494 seq=1086649026` |
| MemoryPack/VT+Explicit order | 35 / 40 | ok | ok |
| Google.Protobuf | 30 / 35 | ok | ok |
| protobuf-net | 30 / 35 | ok | ok |
| sproto | 78 / 92 | ok | ok |

