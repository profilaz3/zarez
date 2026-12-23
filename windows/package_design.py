"""Package the offline guide and design assets from the reviewed gallery."""
import argparse
import base64
import hashlib
import json
from pathlib import Path
import re
from xml.etree import ElementTree
import zipfile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parents[2]
MIME = {".svg": "image/svg+xml", ".png": "image/png", ".ico": "image/x-icon",
        ".woff2": "font/woff2", ".txt": "text/plain", ".mp4": "video/mp4"}
ASSET = re.compile(r"(?:Artwork|Screens|Fonts|Icons)/[A-Za-z0-9-]+\.(?:png|svg|ico|woff2|txt|mp4)\b")


def pack(source: Path, output: Path):
    index = (source / "index.html").read_text(encoding="utf-8")
    assets = {p.relative_to(source).as_posix(): p.read_bytes() for p in source.glob("*/*")
              if ASSET.fullmatch(p.relative_to(source).as_posix()) and p.is_file()
              and not p.is_symlink() and p.resolve().is_relative_to(source)}
    icons = json.loads((HERE / "icons.json").read_text(encoding="utf-8"))
    for name, drawing in icons.items():
        svg = ElementTree.fromstring(assets[f"Icons/{name}.svg"])
        if [p.get("d") for p in svg.findall("{*}path")] != [drawing] or drawing not in index:
            raise ValueError(f"Guide and Windows icon differ for {name}")
    for view in ("Models", "Writing", "Statistics"):
        if assets[f"Screens/{view}.png"] == assets[f"Screens/{view}-night.png"]:
            raise ValueError(f"Duplicate light and dark captures for {view}")
    for theme in ("light","dark"):
        path = f"Screens/Indicator-motion-{theme}.png"
        if path not in index or b"acTL" not in assets[path][:256]:
            raise ValueError(f"Missing animated indicator in {theme} mode")
    if b"ftyp" not in assets["Screens/Dictate-demo.mp4"][:32]:
        raise ValueError("Missing dictation recording")

    def inline(match):
        key = match.group()
        data = base64.b64encode(assets[key]).decode("ascii")
        return f"data:{MIME[Path(key).suffix]};base64,{data}"

    page = ASSET.sub(inline, index)
    if re.search(r"(?:Artwork|Screens|Fonts|Icons)/", page):
        raise ValueError("The offline guide still refers to local assets")
    output.mkdir(parents=True, exist_ok=True)
    guide, kit = output / "Zarez-Design.html", output / "Zarez-Design.zip"
    guide.write_bytes(page.encode("utf-8"))
    assets["index.html"] = index.encode("utf-8")
    with zipfile.ZipFile(kit, "w", compression=zipfile.ZIP_DEFLATED, compresslevel=8) as archive:
        for name, data in sorted(assets.items()):
            entry = zipfile.ZipInfo(f"Zarez-Design/{name}")
            entry.external_attr = 0o100644 << 16
            archive.writestr(entry, data, zipfile.ZIP_DEFLATED, 8)
    with zipfile.ZipFile(kit) as archive:
        if archive.testzip() is not None:
            raise ValueError("The design archive failed its integrity check")
    for path in (guide, kit):
        print(hashlib.sha256(path.read_bytes()).hexdigest(), path.name, sep="  ")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--source", type=Path, default=ROOT / "Zarez-Design")
    parser.add_argument("--out", type=Path, default=ROOT)
    args = parser.parse_args()
    pack(args.source.resolve(), args.out.resolve())
