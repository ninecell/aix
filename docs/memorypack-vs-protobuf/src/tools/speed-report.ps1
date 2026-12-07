# 把 BenchmarkDotNet 的 CSV 报告拼成一张对比表：results/bench/results/*-report.csv -> results/speed.md
# 用法（serlab 目录下）：powershell -File tools\speed-report.ps1
# 每格 = 平均耗时 + 相对同形状 MemoryPack/Object 的倍数；分配量单独一张表。失败或缺失的基准显示 "-"。
# 注意：本文件必须带 UTF-8 BOM 保存——Windows PowerShell 5.1 读无 BOM 文件按 ANSI 解码，中文注释会把换行吃掉导致解析错误。
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$csvDir = Join-Path $root 'results\bench\results'
$outFile = Join-Path $root 'results\speed.md'
$baseline = 'MemoryPack/Object'
$methods = 'Encode', 'Decode', 'EncodeReuse', 'DecodeReuse'
$shapeOrder = 'Move', 'Aoi', 'Chat', 'Bag', 'Rank', 'Map'
# 数字一律按不变区域格式化，免得系统区域设置把小数点变成逗号
$inv = [Globalization.CultureInfo]::InvariantCulture

# 行序：先按 $order 的前缀匹配，变体（带 struct / packed 之类后缀的）排到同前缀的最后。
$order = 'MemoryPack/Object', 'MemoryPack/VersionTolerant', 'MemoryPack/', 'Google.Protobuf', 'protobuf-net', 'sproto'
function Get-OrderKey([string]$n) {
    $i = -1
    for ($k = 0; $k -lt $order.Count; $k++) { if ($n.StartsWith($order[$k])) { $i = $k; break } }
    if ($i -lt 0) { return 999 }
    return $i * 10 + [int](-not ($order -ccontains $n))
}

# 解析不出来返回 $null（失败基准的格子是文字不是数字），Fmt-* 遇到 $null 输出 "-"
function Parse-Time([string]$s) {
    if ($s -match '^([\d\.,]+)\s*(ns|us|ms|s)$') {
        $v = [double]::Parse($Matches[1], $inv)
        switch ($Matches[2]) { 'ns' { $v } 'us' { $v * 1e3 } 'ms' { $v * 1e6 } 's' { $v * 1e9 } }
    } else { $null }
}
function Parse-Bytes([string]$s) {
    if ($s -match '^([\d\.,]+)\s*(B|KB|MB|GB)$') {
        $v = [double]::Parse($Matches[1], $inv)
        switch ($Matches[2]) { 'B' { $v } 'KB' { $v * 1KB } 'MB' { $v * 1MB } 'GB' { $v * 1GB } }
    } else { $null }
}
function Fmt-Time($ns) {
    if ($null -eq $ns) { return '-' }
    if ($ns -ge 1e6) { [string]::Format($inv, '{0:N2} ms', ($ns / 1e6)) }
    elseif ($ns -ge 1e3) { [string]::Format($inv, '{0:N2} us', ($ns / 1e3)) }
    else { [string]::Format($inv, '{0:N1} ns', $ns) }
}
function Fmt-Bytes($b) {
    if ($null -eq $b) { return '-' }
    if ($b -ge 1MB) { [string]::Format($inv, '{0:N2} MB', ($b / 1MB)) }
    elseif ($b -ge 1KB) { [string]::Format($inv, '{0:N2} KB', ($b / 1KB)) }
    else { [string]::Format($inv, '{0:N0} B', $b) }
}

# BenchmarkDotNet 的参数列会截短长名字（"MemoryPack/VersionTolerant" -> "Memor(...)erant [26]"），
# 用 sizes.csv 里的完整名按"前缀 + 后缀"还原；形状按文件名里的 *Bench 归组。
function Read-RawRows {
    $full = @{}
    foreach ($s in (Get-Content -Encoding UTF8 (Join-Path $root 'results\sizes.csv') | ConvertFrom-Csv)) { $full[$s.shape] += @($s.codec) }
    foreach ($file in Get-ChildItem $csvDir -Filter '*-report.csv') {
        if ($file.Name -notmatch '\.([A-Za-z]+)Bench-report\.csv$') { throw "cannot parse shape from file name '$($file.Name)'" }
        $shape = $Matches[1]
        if ($shapeOrder -cnotcontains $shape) { throw "unknown shape '$shape' in '$($file.Name)'" }
        foreach ($r in (Get-Content -Encoding UTF8 $file.FullName | ConvertFrom-Csv)) {
            $name = $r.Codec -replace ' \[\d+\]$', ''
            if ($name -match '^(.*)\(\.\.\.\)(.*)$') {
                $hit = @($full[$shape] | Where-Object { $_.StartsWith($Matches[1]) -and $_.EndsWith($Matches[2]) })
                if ($hit.Count -eq 1) { $name = $hit[0] } else { throw "cannot restore truncated codec name '$($r.Codec)' for shape $shape" }
            }
            [pscustomobject]@{ Shape = $shape; Method = $r.Method; Codec = $name; Ns = Parse-Time $r.Mean; Bytes = Parse-Bytes $r.Allocated }
        }
    }
}
function Format-Row($rows, [string]$codec, [switch]$Alloc) {
    $cells = foreach ($m in $methods) {
        $cell = $rows | Where-Object { $_.Codec -eq $codec -and $_.Method -eq $m } | Select-Object -First 1
        if (-not $cell) { '-'; continue }
        if ($Alloc) { Fmt-Bytes $cell.Bytes; continue }
        if ($null -eq $cell.Ns) { '-'; continue }
        $base = $rows | Where-Object { $_.Codec -eq $baseline -and $_.Method -eq $m } | Select-Object -First 1
        # 基线自己失败/缺失时只给绝对值，倍数没有意义
        if ($null -ne $base.Ns -and $base.Ns -gt 0) { [string]::Format($inv, '{0} (x{1:N2})', (Fmt-Time $cell.Ns), ($cell.Ns / $base.Ns)) }
        else { Fmt-Time $cell.Ns }
    }
    "| $codec | " + ($cells -join ' | ') + ' |'
}
function New-MdTable($rows, [string]$title, [switch]$Alloc) {
    # 括号不能省：数组字面量里逗号优先级高于加号，不括起来表头会被拆成三行
    $lines = @($title, '', ('| Codec | ' + ($methods -join ' | ') + ' |'), ('|---|' + ('---:|' * $methods.Count)))
    $codecs = $rows.Codec | Sort-Object -Unique | Sort-Object @{ Expression = { Get-OrderKey $_ } }, @{ Expression = { $_ } }
    foreach ($c in $codecs) { $lines += Format-Row $rows $c -Alloc:$Alloc }
    return ($lines -join "`n")
}

$rows = @(Read-RawRows)
if ($rows.Count -eq 0) { throw "no report csv found under $csvDir" }
$md = foreach ($shape in $shapeOrder) {
    $group = @($rows | Where-Object { $_.Shape -eq $shape })
    if ($group.Count -eq 0) { continue }
    New-MdTable $group "## $shape"
    ''
    New-MdTable $group 'Allocated bytes per operation:' -Alloc
    ''
}
$header = @(
    '# Speed Results',
    '',
    'Mean time per operation; "(xN)" = relative to MemoryPack/Object in the same shape and method (smaller is better).',
    'Encode/Decode = plain API, new buffers and objects every call. EncodeReuse/DecodeReuse = the lowest-allocation call each library offers (reused write buffer / reused target object); what is actually reused differs per library, so compare the Reuse columns within one library only (details in README.md).',
    'BenchmarkDotNet, InProcessEmit toolchain.',
    ''
)
$text = ($header -join "`n") + "`n" + ($md -join "`n")
[IO.File]::WriteAllText($outFile, $text, (New-Object Text.UTF8Encoding $false))
Write-Host "wrote $outFile"
