"""Shared checks and staging for windows/package.py.

Packages come from an explicit model-free file list. Nothing enumerates the
installation directory, which can contain personal data.
"""
from pathlib import Path, PureWindowsPath
import hashlib
import shutil
import zipfile
from typing import BinaryIO

HERE = Path(__file__).resolve().parent
BASE = HERE.parent.parent


def digest(stream: BinaryIO) -> str:
    sha = hashlib.sha256()
    for block in iter(lambda: stream.read(1024 * 1024), b''):
        sha.update(block)
    return sha.hexdigest()


def manifest(exe: Path) -> dict[str, Path]:
    records = {}
    for line in (HERE / 'payload.sha256').read_text(encoding='utf8').splitlines():
        expected, name = line.split('  ', 1)
        with (BASE / name).open('rb') as f:
            if digest(f) != expected:
                raise ValueError('Unexpected runtime file ' + name)
        records[name] = BASE / name
    for name in ('README.txt', 'Speech-Models.txt', 'Writing/README.txt',
                 'Writing/MODELS.txt', 'Writing/SHA256SUMS.txt', 'Writing/Bolt-NOTICE.txt',
                 'verification/prompts/results.html'):
        records[name] = BASE / name
    records['CohereDictation.exe'] = exe
    return validate(records)


def validate(records: dict[str, Path]) -> dict[str, Path]:
    for name, path in records.items():
        if (name.startswith('/') or '..' in Path(name).parts or
            any(char in name for char in ('\\', '$', '"', ':', '*', '?')) or
            path.is_symlink() or not path.is_file() or path.stat().st_size > 100 * 1024 * 1024 or
            name.lower().endswith(('.gguf', '.ini', '.csv', '.tsv', '.partial', '.log', '.tmp'))):
            raise ValueError('Unexpected package entry ' + name)
    return dict(sorted(records.items()))


def stage(files: dict[str, Path], work: Path, portable: str) -> None:
    install, remove, directories = [], [], set()
    current = None
    with zipfile.ZipFile(work / portable, 'x', compression=zipfile.ZIP_DEFLATED,
                         compresslevel=9, allowZip64=False) as bundle:
        for name, path in files.items():
            target = work / 'files' / name
            target.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(path, target)
            bundle.write(target, name)
            rel = PureWindowsPath(name)
            folder = str(rel.parent) if str(rel.parent) != '.' else ''
            dest_dir = '$INSTDIR' + ('\\' + folder if folder else '')
            if current != dest_dir:
                current = dest_dir
                install.append('SetOutPath "' + dest_dir + '"')
            install.append('File "files\\' + str(rel) + '"')
            remove.append('Delete "$INSTDIR\\' + str(rel) + '"')
            directories.update(p for p in rel.parents if str(p) != '.')
    for directory in sorted(directories, key=lambda p: (-len(p.parts), str(p))):
        remove.append('RMDir "$INSTDIR\\' + str(directory) + '"')
    for stem, lines in [('install', install), ('uninstall', remove)]:
        (work / (stem + '.nsh')).write_text('\n'.join(lines) + '\n', encoding='utf8')


def verify(files: dict[str, Path], work: Path, portable: str) -> None:
    with zipfile.ZipFile(work / portable) as z:
        if z.namelist() != list(files):
            raise ValueError('Unexpected portable package manifest')
        for name, path in files.items():
            with path.open('rb') as local, z.open(name) as member:
                if digest(local) != digest(member):
                    raise ValueError('Bad ZIP entry ' + name)
