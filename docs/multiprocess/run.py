"""Build three isolated editions, check fault handling, then collect serial samples."""
import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile


SOURCE = Path(__file__).resolve().parent / 'src'


def build(root):
    source = root / 'src'
    source.mkdir()
    for path in SOURCE.glob('*.cs*'):
        if path.suffix in ('.cs', '.csproj'):
            shutil.copyfile(path, source / path.name)
    for version in (1, 2, 3):
        subprocess.run(['dotnet', 'build', 'Lab.csproj', '-c', 'Release', '--no-incremental',
                        f'-p:Edition=V{version}', '-o', root / f'v{version}', '-v:q'],
                       cwd=source, check=True)
    return root / 'v1' / ('Lab.exe' if os.name == 'nt' else 'Lab')


def cases(index):
    # Rotate the first transport, without running two timed programs together.
    local = ['local', 'pipe', 'tcp']
    remote = ['pipe', 'tcp']
    for suite in ('bench', 'battle'):
        offset = index % len(local)
        for mode in local[offset:] + local[:offset]:
            yield suite, mode
    for size, scenario in [(100_000, 'single'), (100_000, 'shared'), (100_000, 'delay'),
                           (100_000, 'reject'), (1_000_000, 'single'), (1_000_000, 'shared')]:
        for mode in remote[::1 if index % 2 == 0 else -1]:
            yield 'reload', mode, str(size), scenario


def collect(exe, log, rounds, pin):
    env = dict(os.environ, DOTNET_TieredCompilation='0', LAB_PIN='1' if pin else '0')

    def measure(number, args):
        result = subprocess.run([exe, *args], check=True, env=env, cwd=exe.parent,
                                stdout=subprocess.PIPE, text=True, timeout=90)
        rows = result.stdout.splitlines()
        expected = {'check': 1, 'bench': 3, 'battle': 2, 'reload': 1}
        prefix = f'{args[0]} mode={args[1]} '
        if len(rows) != expected[args[0]] or not all(row.startswith(prefix) for row in rows):
            raise ValueError(f'Unexpected output for {args}: {rows}')
        for row in rows:
            print(f'{row} round={number}', file=log, flush=True)

    for mode in ('pipe', 'tcp'):
        measure(0, ('check', mode))
    for index in range(rounds):
        for args in cases(index):
            measure(index + 1, args)
        print(f'Round {index + 1}/{rounds} passed', flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('output', type=Path, help='new raw result file')
    parser.add_argument('--rounds', type=int, default=5, help='0 runs only the checks')
    parser.add_argument('--pin', action='store_true', help='Windows only: use logical CPUs 0,2,...,14')
    args = parser.parse_args()
    if args.rounds < 0 or (args.pin and os.name != 'nt'):
        parser.error('Invalid round count or unsupported affinity')
    with tempfile.TemporaryDirectory(prefix='aix-process-') as folder:
        exe = build(Path(folder))
        with args.output.open('x', encoding='utf-8', newline='\n') as log:
            collect(exe, log, args.rounds, args.pin)


if __name__ == '__main__':
    main()
