"""Export the Zarez artwork from the same outlines used by the WPF desktop.

Use Python 3.9+ and CairoSVG. This is a design-time step. The Windows build
uses the checked-in multi-resolution ICO and does not depend on CairoSVG.
"""
import argparse
from pathlib import Path
import json
import struct

import cairosvg

HERE = Path(__file__).resolve().parent
BRAND = json.loads((HERE / 'brand.json').read_text(encoding='utf8'))
NAME = BRAND['name']
SIGNAL, PAPER, INK = (BRAND[k] for k in ('color', 'white', 'ink'))
SIZES = (16, 20, 24, 32, 40, 48, 64, 96, 128, 256)


def document(body, width=64, height=64):
    return (f'<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}" '
            f'viewBox="0 0 {width} {height}" role="img" aria-label="{NAME}">\n'
            f'  <title>{NAME}</title>\n  {body}\n</svg>\n').encode('utf8')


def letterforms(color):
    paths = ' '.join(BRAND['wordmark'])
    return f'<path fill-rule="evenodd" fill="{color}" d="{paths}"/>'


def symbol(color, small=False):
    paths = ' '.join(BRAND['tray' if small else 'mark'])
    return f'<path fill="{color}" d="{paths}"/>'


def icon(small=False):
    return f'<rect width="64" height="64" rx="16" fill="{SIGNAL}"/>\n  {symbol(PAPER, small)}'


def lockup(color):
    mark = '<g transform="translate(-11.2 -11.2) scale(1.35)">' + symbol(SIGNAL) + '</g>'
    return document(mark + '\n  <g transform="translate(78 13) scale(.79)">' +
                    letterforms(color) + '</g>', 217, 64)


def render(svg, pixels):
    return cairosvg.svg2png(bytestring=svg, output_width=pixels)


def windows_icon():
    # A 16 px tile uses a wider gap between the strokes and an open tail.
    images = [(n, render(document(icon(n <= 24)), n)) for n in SIZES]
    offset = 6 + len(images) * 16
    result = bytearray(struct.pack('<HHH', 0, 1, len(images)))
    for n, body in images:
        result.extend(struct.pack('<BBHHHII', n % 256, n % 256, 0, 1, 32, len(body), offset))
        offset += len(body)
    return bytes(result) + b''.join(png for _, png in images)


def export(dest):
    dest.mkdir(parents=True, exist_ok=True)
    for stem, svg, width in [
        (NAME, lockup(INK), 1736),
        (NAME + '-on-dark', lockup(PAPER), 1736),
        (NAME + '-icon', document(icon()), 1024),
        (NAME + '-symbol', document(symbol(SIGNAL)), 1024),
        (NAME + '-wordmark', document(letterforms(INK), 176, 49), 1408),
        (NAME + '-wordmark-on-dark', document(letterforms(PAPER), 176, 49), 1408),
    ]:
        (dest / (stem + '.svg')).write_bytes(svg)
        (dest / (stem + '.png')).write_bytes(render(svg, width))
    (dest / (NAME + '.ico')).write_bytes(windows_icon())


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--icons', action='store_true', help='Regenerate the application icon')
    parser.add_argument('--export', type=Path, help='Write the vector, PNG and ICO kit')
    parser.add_argument('--indicator', action='store_true', help='Regenerate the untiled indicator outline')
    options = parser.parse_args()
    if options.indicator:
        from ink import native_mark
        (HERE / 'indicator_mark.hpp').write_text(native_mark(BRAND), encoding='utf8')
    if options.icons:
        (HERE / 'App.ico').write_bytes(windows_icon())
    if options.export:
        export(options.export)
    if not options.icons and not options.export and not options.indicator:
        parser.print_help()
