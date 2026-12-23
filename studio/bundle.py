"""Produce one offline WebView2 document using only the Python standard library."""
from pathlib import Path
import base64
from html import escape
import json
import sys

here = Path(__file__).resolve().parent
icons = {}
for file in sorted((here / "icons").glob("*.svg")):
    svg = file.read_text(encoding="utf-8")
    icons[file.stem] = " ".join(svg[svg.index(">", svg.index("<svg")) + 1:svg.index("</svg>")].split())
notices = "\n\n".join(f.name+"\n\n"+f.read_text(encoding="utf-8")
                     for f in sorted((here / "vendor").glob("*.txt")))
page = (here / "index.html").read_text(encoding="utf-8").replace("__NOTICES__", escape(notices))
css = "\n".join((here / name).read_text(encoding="utf-8") for name in ("style.css", "writing.css", "models.css"))
script = "\n".join((here / name).read_text(encoding="utf-8") for name in ("app.js", "writer-tests.js", "writing.js", "bolt.js", "models.js"))
assert "</script" not in script.lower()
html = (page.replace("__STYLE__", css)
            .replace("__FONT__", base64.b64encode((here / "inter.woff2").read_bytes()).decode())
            .replace("__ICONS__", json.dumps(icons, separators=(",", ":")))
            .replace("__SCRIPT__", script))
if len(html.encode("utf-16-le")) >= 2 * 1024 * 1024:
    raise ValueError("Document too large for NavigateToString")
Path(sys.argv[1]).write_text(html, encoding="utf-8")
