"""Build the untiled Zarez mark used by the Win32 recording surface."""
from fontTools.pens.recordingPen import RecordingPen
from fontTools.svgLib.path import parse_path


def cubic_outline(path):
    # GDI PolyBezier expects one starting point and three points per cubic.
    commands = RecordingPen()
    parse_path(path, commands)
    points = []
    for kind, args in commands.value:
        if kind in ('moveTo', 'curveTo'):
            points.extend(args)
        elif kind == 'qCurveTo':
            ctrl, end = args
            for side in (points[-1], end):
                points.append(tuple((a + 2*b)/3 for a, b in zip(side, ctrl)))
            points.append(end)
        elif kind == 'lineTo':
            points.extend([points[-1], args[0], args[0]])
        elif kind != 'closePath':
            raise ValueError(kind)
    if len(points) % 3 != 1 or points[0] != points[-1]:
        raise ValueError('Expected one closed cubic outline')
    return points


def native_mark(brand):
    out = ['// Generated from brand.json by identity.py --indicator',
           '#pragma once', 'namespace indicator {', 'struct ControlPoint { float x,y; };']
    for kind in ('mark', 'tray'):
        out.append('constexpr ControlPoint ' + kind + 'Outline[] = {')
        for x, y in cubic_outline(brand[kind][2]):
            out.append(f'    {{{x:.4f}f, {y:.4f}f}},')
        out.append('};')
    out.append('} // namespace indicator')
    return '\n'.join(out) + '\n'
