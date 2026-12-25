"""Build the native Windows setup and portable distribution from an allowlist."""
import argparse
import json
import os
import re
from pathlib import Path
import shutil
import subprocess
import tempfile

HERE = Path(__file__).resolve().parent
import bundle as common

BRAND = json.loads((HERE / "brand.json").read_text(encoding="utf8"))
APP = BRAND["name"]
if not (APP.isalpha() and APP.isascii() and 2 <= len(APP) <= 24):
    raise ValueError("Invalid application name")
SETUP = APP + "-Setup-Windows-x64.exe"
PORTABLE = APP + "-Portable-Windows-x64.zip"
SUMS = APP + "-SHA256.txt"
FONTS = [f"Fonts/Inter{weight}.ttf" for weight in (400, 500, 600, 700)]


def style_report(text: str) -> str:
    """Use the desktop lockup without touching the embedded benchmark records."""
    start = text.index('<div class="brand">')
    end = text.index('</div>', start)
    logo = (f'<div class="brand"><svg viewBox="0 0 217 64" role="img" aria-label="{APP}">'
            f'<path transform="translate(-11.2 -11.2) scale(1.35)" fill="{BRAND["color"]}" d="{" ".join(BRAND["mark"])}"/>'
            f'<path transform="translate(78 13) scale(.79)" fill-rule="evenodd" '
            f'fill="{BRAND["ink"]}" d="{" ".join(BRAND["wordmark"])}"/></svg>')
    text = text[:start] + logo + text[end:]
    palette = {
        "#17233c": BRAND["ink"], "#586880": "#676661", "#dce3ed": "#e6e4de",
        "#6450b7": "#68559d", "#00786c": "#bd3814", "#e0f6f1": "#fdebe3",
        "#efedff": "#f0ecfc", "#f6f8fc": "#fbfaf8", "#e8faf5": "#fff2eb",
        "#cbe5e1": "#fad9ca", "#e6ebf2": "#ebe9e4",
    }
    head, body = text.split('</style>', 1)
    for src, dest in palette.items():
        head = head.replace(src, dest)
    return head.replace('.brand svg{width:32px', '.brand svg{width:109px') + '</style>' + body


def compact_writers(text: str, catalog: Path) -> str:
    """Retain upstream license and attribution lines for downloadable files."""
    available = {}
    for row in catalog.read_text(encoding="utf8").splitlines():
        key, *values = row.split("\t")
        available[key] = values
    sections = []
    for section in text.strip().split("\n\n"):
        match = re.search(r"\(([a-z0-9]+)\)$", section.splitlines()[0])
        if match:
            key = match.group(1)
            if key not in available:
                continue
            if any(value not in section for value in available.pop(key)):
                raise ValueError("Incorrect writer metadata for " + key)
        elif "Download " in section:
            raise ValueError("Unrecognized writer entry")
        sections.append(section)
    if available:
        raise ValueError("Missing writer notices for " + ", ".join(available))
    return "\n\n".join(sections) + "\n"


def stage_files(build: Path, work: Path) -> dict[str, Path]:
    files = common.manifest(build / "CohereDictation.exe")
    files[APP + ".exe"] = files.pop("CohereDictation.exe")
    files["verification/cleanup/results.html"] = HERE.parents[2] / "verification/cleanup/results.html"
    for profile in ("fast", "sotto", "spokenly", "whispy"):
        for notice in (["LICENSE", "NOTICE"] + (["ADDITIONAL_TERMS.md", "MODIFICATIONS.md"] if profile == "fast" else [])):
            name = f"licenses/cleaners/{profile}/{notice}"
            files[name] = HERE.parents[2] / name
    for old_name in ("CohereDictation.exe", "Exaro.exe"):
        if old_name.casefold() != (APP + ".exe").casefold():
            files[old_name] = build / "legacy.exe"
    for name in ["Studio.exe", "Studio.exe.config", "Hardware.exe", "Capture.exe",
                 "MeetBridge.exe", "MeetBridge.exe.config", "com.zarez.meet.json", *FONTS]:
        files["Desktop/" + name] = build / "Desktop" / name
    for name in ("manifest.json", "worker.js", "content.js", "signals.js",
                 "icon16.png", "icon32.png", "icon48.png", "icon128.png"):
        files["Google Meet/" + name] = HERE / "meet/extension" / name
    for name in ("Inter-LICENSE.txt", "Lucide-LICENSE.txt", "Writing-NOTICE.txt"):
        files["licenses/" + name] = HERE.parent / "licenses" / name
    # Never take text from user settings, logs, or models. Supply the new
    # quick start and keep the engine attribution and manual download details.
    for name in ("README.txt", "Writing/README.txt", "Speech-Models.txt", "Writing/MODELS.txt",
                 "Writing/Bolt-NOTICE.txt", "Start on CPU.cmd", "verification/prompts/results.html"):
        source = {"README.txt": HERE / "Readme.txt", "Speech-Models.txt": build / "Speech-Models.txt",
                  "Writing/README.txt": HERE / "Writing-Readme.txt"}.get(name, files[name])
        text = source.read_text(encoding="utf-8").replace("@APP@", APP)
        if name == "Writing/MODELS.txt":
            text = compact_writers(text, build / "writers.tsv")
            text = text.replace(r"in %LOCALAPPDATA%\Zarez\Writing.",
                                "in the Writing subfolder of the model folder shown in Models > This PC.\n"
                                r"The default is %LOCALAPPDATA%\Zarez\Writing.")
        if name != "README.txt":
            text = text.replace("Cohere Dictation", APP).replace("CohereDictation.exe", APP + ".exe")
        if name.endswith(".html"):
            text = style_report(text)
        dest = work / "docs" / name
        dest.parent.mkdir(parents=True, exist_ok=True)
        dest.write_bytes(text.replace("\n", "\r\n").encode("utf-8"))
        files[name] = dest
    # The checksum list has to match the notices as they ship.
    listed = files["Writing/SHA256SUMS.txt"].read_text(encoding="utf-8").splitlines()
    sums = work / "docs/Writing/SHA256SUMS.txt"
    lines = []
    for line in listed:
        name = line.split("  ", 1)[1]
        with files["Writing/" + name].open("rb") as stream:
            lines.append(common.digest(stream) + "  " + name + "\n")
    sums.write_text("".join(lines), encoding="utf-8", newline="\n")
    files["Writing/SHA256SUMS.txt"] = sums
    setup = work / "installer"
    for name in ["Install.exe", "Install.exe.config", *FONTS]:
        target = setup / name
        target.parent.mkdir(parents=True, exist_ok=True)
        shutil.copyfile(build / "installer" / name, target)
    return common.validate(files)


def pack(build: Path, output: Path) -> None:
    output.mkdir(exist_ok=True, parents=True)
    publish = [SETUP, PORTABLE]
    with tempfile.TemporaryDirectory(dir=output) as path:
        work = Path(path)
        files = stage_files(build, work)
        common.stage(files, work, PORTABLE)
        shutil.copyfile(HERE / "installer/setup.nsi", work / "setup.nsi")
        shutil.copyfile(HERE / "App.ico", work / "app.ico")
        subprocess.run(["makensis", "-V3", "-DAPP=" + APP, "setup.nsi"], cwd=work, check=True)
        common.verify(files, work, PORTABLE)
        checksums = []
        for name in publish:
            with (work / name).open("rb") as stream:
                line = common.digest(stream) + "  " + name
            checksums.append(line + "\n")
            print(line, (work / name).stat().st_size, "bytes")
        (work / SUMS).write_text("".join(checksums), encoding="ascii")
        for name in [*publish, SUMS]:
            os.replace(work / name, output / name)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    pack(args.build.resolve(), args.out.resolve())
