# sproto cross-check: sproto-Csharp vs the reference implementation (cloudwu/sproto)
Generated 2026-12-02 19:41 (local time).

Reference = cloudwu/sproto: Lua files from ext/sproto-lua-upstream @ e93fd5a; C core built from pinned commit 5b63245c5ebd243cad495b4fc1755ba8b6064ba6 into ext/sproto-lua-build/sproto/core.dll (see tools/build-sproto-xcheck-deps.cmd why it is pinned).
Lua interpreter: lua
'reference bytes' = the reference decodes the sproto-Csharp bytes and encodes the result again.
'C# reads reference bytes' = sproto-Csharp decodes the reference's bytes and the result is compared with the sample.
'packed identical' = the reference's sproto.pack of the same sproto-Csharp bytes vs the sproto-Csharp packed sample.

| Type | sproto-Csharp bytes | reference bytes | bytes identical | reference reads C# bytes | C# reads reference bytes | packed identical |
|---|---:|---:|---|---|---|---|
| Move | 78 | 78 | yes | ok | ok | yes |
| MoveFix | 54 | 54 | yes | ok | ok | yes |
| Aoi | 2696 | 2696 | yes | ok | ok | yes |
| AoiFix | 2216 | 2216 | yes | ok | ok | yes |
| Chat | 141 | 141 | yes | ok | ok | yes |
| Bag | 2936 | 2936 | yes | ok | ok | yes |
| Rank | 1674 | 1674 | yes | ok | ok | yes |
| Map | 4105 | 4105 | yes | ok | ok | yes |

Result: all 8 types identical in both directions and after pack.
