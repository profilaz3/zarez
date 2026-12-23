"""Build static WPF faces from the licensed Inter source in this tree."""
from pathlib import Path
import sys

from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont

SOURCE = Path(__file__).resolve().parents[1] / "studio" / "inter.woff2"


def make_fonts(output: Path) -> None:
    output.mkdir(parents=True, exist_ok=True)
    font = TTFont(SOURCE, recalcTimestamp=False)
    for weight in (400, 500, 600, 700):
        static = instantiateVariableFont(font, {"wght": weight}, updateFontNames=True)
        static.flavor = None
        static.save(output / f"Inter{weight}.ttf")


if __name__ == "__main__":
    make_fonts(Path(sys.argv[1]))
