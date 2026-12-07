-- sproto 交叉核对：参考实现（cloudwu/sproto）能不能读 sproto-Csharp 编出的字节，以及两边各自编同一份数据是否逐字节相同。
-- 用法（serlab 目录下）：
--   lua tools\sp-xcheck.lua <参考实现源码目录> <编译出 sproto\core.dll 的目录> <数据目录>
-- 数据目录里读：<key>.cs.bin（sproto-Csharp 原样编码的样本）
-- 写：<key>.lua.bin（参考实现解码后重新编码）、<key>.lua.packed.bin（参考实现对同一份 C# 字节做 sproto.pack）、
--      xcheck.txt（参考实现解码成功与否，每行 key \t ok 或 error: ...）
-- 后续的比对（长度、逐字节、C# 侧解回来核对样本）在 SerBench 的 sp-xcheck 模式里做。
-- C core 是按哪个 Lua 编的就得用哪个 Lua 跑（见 build-sproto-xcheck-deps.cmd），这里只认 5.4。
assert(_VERSION == "Lua 5.4", "sp-xcheck needs Lua 5.4 (the C core is built against it), got " .. tostring(_VERSION))
local upstream, build, data = arg[1], arg[2], arg[3]
assert(upstream and build and data, "usage: lua sp-xcheck.lua <upstream dir> <build dir> <data dir>")
package.path = upstream .. "/?.lua;" .. package.path
package.cpath = build .. "/?.dll;" .. package.cpath

local parser = require "sprotoparser"
local sproto = require "sproto"

-- 字段名和编号与 Formats/Sp.cs 一致
local schema = [[
.Move {
    id 0 : integer
    x 1 : double
    y 2 : double
    z 3 : double
    yaw 4 : double
    seq 5 : integer
}
.MoveFix {
    id 0 : integer
    x 1 : integer
    y 2 : integer
    z 3 : integer
    yaw 4 : integer
    seq 5 : integer
}
.Entity {
    id 0 : integer
    type 1 : integer
    x 2 : double
    y 3 : double
    z 4 : double
    hp 5 : integer
}
.EntityFix {
    id 0 : integer
    type 1 : integer
    x 2 : integer
    y 3 : integer
    z 4 : integer
    hp 5 : integer
}
.Aoi {
    entity 0 : *Entity
}
.AoiFix {
    entity 0 : *EntityFix
}
.Chat {
    uid 0 : integer
    name 1 : string
    text 2 : string
    time 3 : integer
    channel 4 : integer
}
.Item {
    uid 0 : integer
    cfg_id 1 : integer
    count 2 : integer
    level 3 : integer
    quality 4 : integer
}
.Bag {
    item 0 : *Item
}
.RankEntry {
    rank 0 : integer
    name 1 : string
    score 2 : integer
    avatar 3 : integer
}
.Rank {
    entry 0 : *RankEntry
}
.Map {
    tiles 0 : *integer
}
]]

local sp = sproto.new(parser.parse(schema))

-- <close>：离开作用域自动关句柄，中途出错也不漏；写失败在关的时候同样抛出来
local function readfile(path)
    local f <close> = assert(io.open(path, "rb"))
    return f:read("a")
end

local function writefile(path, data)
    local f <close> = assert(io.open(path, "wb"))
    assert(f:write(data))
end

local keys = { "Move", "MoveFix", "Aoi", "AoiFix", "Chat", "Bag", "Rank", "Map" }
local report = {}
for _, key in ipairs(keys) do
    local path = data .. "/" .. key
    -- 上一次留下的输出先删掉：这个类型失败时不会留下旧文件充数（SerBench 那边跑之前也删一遍）
    os.remove(path .. ".lua.bin")
    os.remove(path .. ".lua.packed.bin")
    local ok, err = pcall(function()
        -- 两份结果都算出来再落盘，中途出错不留半截文件
        local cs = readfile(path .. ".cs.bin")
        local tbl = sp:decode(key, cs)
        local re = sp:encode(key, tbl)
        local packed = sproto.pack(cs)
        writefile(path .. ".lua.bin", re)
        writefile(path .. ".lua.packed.bin", packed)
    end)
    -- 错误信息压成一行，xcheck.txt 是按行、按 tab 解析的
    report[#report + 1] = key .. "\t" .. (ok and "ok" or ("error: " .. (tostring(err):gsub("%s+", " "))))
end
writefile(data .. "/xcheck.txt", table.concat(report, "\n") .. "\n")
print(table.concat(report, "\n"))
