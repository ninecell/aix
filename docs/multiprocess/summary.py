"""Summarize complete runs. Use medians across runs, not pooled percentiles."""
from collections import defaultdict
from pathlib import Path
from statistics import median
import sys


def require(condition):
    if not condition:
        raise ValueError('Incomplete or inconsistent samples')


def load(path, rounds):
    groups = defaultdict(dict)
    checked = set()
    for line in path.read_text(encoding='utf-8').splitlines():
        suite, *fields = line.split()
        row = dict(field.split('=', 1) for field in fields)
        mode = row['mode']
        number = int(row['round'])
        if suite == 'check':
            require(row['verified'] == 'true' and row['disconnect'] == row['timeout'] == 'unknown')
            checked.add(mode)
            continue
        if suite == 'reload':
            require((row['committed'] == 'True') == (row['case'] != 'reject'))
            require(int(row['other_ops']) > 0 and int(row['resumed_ops']) == 256)
            size = row['records'] + '/' + row['case']
        elif suite == 'battle':
            require(int(row['complete']) + int(row['incomplete_frames']) == int(row['frames']))
            require(int(row['received']) + int(row['missing']) == int(row['sent']))
            size = row['packets_per_frame']
        else:
            require(suite == 'bench')
            size = row['batch']
        group = groups[suite, size, mode]
        require(number not in group)
        group[number] = row
    require(checked == {'pipe', 'tcp'} and len(groups) == 27)
    require(all(set(group) == set(range(1, rounds + 1)) for group in groups.values()))
    return groups


def report(groups):
    for (suite, size, mode), group in groups.items():
        rows = list(group.values())

        def values(key):
            return [float(row[key]) for row in rows]

        def med(key):
            return median(values(key))

        def total(key):
            return int(sum(values(key)))

        def memory(stage):
            return median(float(r['workers_' + stage]) + float(r['driver_' + stage]) for r in rows) / 2**20

        if suite == 'bench':
            result = f"{med('ops'):.0f} ops/s {med('p50_us'):.3f}/{med('p99_us'):.3f} us worker={med('worker_private') / 2**20:.2f} MiB"
        elif suite == 'battle':
            result = (f"{med('frame_p50_ms'):.3f}/{med('frame_p99_ms'):.3f} ms "
                      f"late={total('over_budget_frames')} missed={total('deadline_misses')}/{total('frames')} "
                      f"missing={total('missing')} incomplete={total('incomplete_frames')} "
                      f"duplicates={total('duplicate_inputs')}/{total('duplicates')} lag99={med('send_lag_p99_ms'):.3f} ms")
        else:
            stages = ('start', 'drain', 'export', 'hash', 'import', 'prepare', 'pause', 'exit')
            result = ' '.join(f'{k}={med(k + "_ms"):.3f}' for k in stages)
            result += (f" max_pause={max(values('pause_ms')):.3f} ms "
                       f"before/overlap={memory('before'):.2f}/{memory('overlap'):.2f} MiB")
        print(suite, size, mode, result)


if __name__ == '__main__':
    if len(sys.argv) not in (2, 3):
        raise SystemExit('Usage: summary.py FILE [EXPECTED_ROUNDS]')
    report(load(Path(sys.argv[1]), int(sys.argv[2]) if len(sys.argv) == 3 else 5))
