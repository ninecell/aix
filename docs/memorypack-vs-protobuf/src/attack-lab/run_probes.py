# 把 AttackLab 的每个探针放进独立子进程跑（堆上限 512 MB），汇总成 UTF-8 报表。
# 用法: python -I run_probes.py <AttackLab.exe> <输出文件> <版本标签> [deep 深度,逗号分隔]
import os
import subprocess
import sys
import time

exe, out, tag = sys.argv[1], sys.argv[2], sys.argv[3]
depths = [int(x) for x in sys.argv[4].split(",")] if len(sys.argv) > 4 else []

env = dict(os.environ)
env["DOTNET_GCHeapHardLimit"] = "0x20000000"   # 512 MB
env["DOTNET_gcServer"] = "0"

HEAP = 512 * 1024 * 1024


def run(args, timeout):
    t = time.time()
    try:
        p = subprocess.run([exe] + args, capture_output=True, timeout=timeout, env=env)
        return p.returncode, p.stdout.decode("utf-8", "replace"), p.stderr.decode("utf-8", "replace"), time.time() - t
    except subprocess.TimeoutExpired as e:
        so = (e.stdout or b"").decode("utf-8", "replace")
        se = (e.stderr or b"").decode("utf-8", "replace")
        return "TIMEOUT", so, se, time.time() - t


def crash_kind(rc, err):
    if rc == "TIMEOUT":
        return "HUNG (killed after timeout)"
    if rc == 0:
        return ""
    low = rc & 0xFFFFFFFF
    name = {0xC0000005: "ACCESS VIOLATION (0xC0000005)", 0xC00000FD: "STACK OVERFLOW (0xC00000FD)",
            0x8007003E: "fail fast 0x8007003E", 0xE0434352: "0xE0434352", 0x80008083: "unhandled 0x80008083"}.get(low, "")
    if "Stack overflow" in err:
        name = "STACK OVERFLOW (message)"
    elif "AccessViolation" in err:
        name = "ACCESS VIOLATION (message)"
    return f"PROCESS EXIT {rc} (0x{low:08x}) {name}".strip()


def fmt_alloc(a):
    if a >= HEAP:
        return f"{a} (>= heap hard limit)"
    return f"{a / 1048576:.1f} MB" if a >= 1048576 else (f"{a / 1024:.1f} KB" if a >= 1024 else f"{a} B")


lines = []
names = run(["list"], 60)[1].split()
rc, so, se, _ = run(["deep-control"], 60)
lines.append(f"## {tag}: deep-control rc={rc} {so.strip()} {se.strip()[:200]}")
for n in names:
    rc, so, se, dt = run(["probe", n], 30)
    result = [l for l in so.splitlines() if l.startswith("RESULT")]
    if result:
        _, size, outcome, alloc, ms, note = result[-1].split("\t")
        lines.append(f"{n}\t{size}\t{outcome}\t{alloc}\t{ms}\t{note}")
    else:
        lines.append(f"{n}\t-\t{crash_kind(rc, se)}\t-\t{dt * 1000:.0f}\t{se.strip().splitlines()[-1][:120] if se.strip() else ''}")
for d in depths:
    for mode in ("deep", "gpb-deep"):
        rc, so, se, dt = run([mode, str(d)], 60)
        result = [l for l in so.splitlines() if l.startswith("RESULT")]
        if result:
            lines.append(f"{mode}-{d}\t" + "\t".join(result[-1].split("\t")[1:]))
        else:
            lines.append(f"{mode}-{d}\t-\t{crash_kind(rc, se)}\t-\t{dt * 1000:.0f}\t{[l for l in se.splitlines() if 'Stack overflow' in l][:1]}")

with open(out, "w", encoding="utf-8", newline="\n") as f:
    f.write(f"# {tag}: probes (child process, GCHeapHardLimit 512 MB)\n")
    f.write("name\tsize\toutcome\talloc\tms\tnote\n")
    f.write("\n".join(lines) + "\n")

# 控制台只打 ASCII
for l in lines:
    print(l.encode("ascii", "replace").decode("ascii"))
