"""Generate src/Monoeq/monoeq.ico and monoeq.png: a black rounded tile with an equalizer curve and its three dots.

Taken from MonoShare, tools/make-icon.py. The PNG is for notifications.

Pure standard library: BMP frames up to 64 px, PNG frames for 128/256 px, 4x4 supersampled for clean edges at every size.
"""
import pathlib, struct, zlib

SIZES = [16, 20, 24, 32, 40, 48, 64, 128, 256]
BACK, FORE = (12, 12, 12), (240, 240, 240)
OUT = pathlib.Path(__file__).resolve().parents[1] / "src" / "Monoeq" / "monoeq.ico"


def inside_rounded(x, y, r=0.2):
    cx, cy = min(max(x, r), 1 - r), min(max(y, r), 1 - r)
    return (x - cx) ** 2 + (y - cy) ** 2 <= r * r


DOTS = [(0.2, 0.66), (0.5, 0.32), (0.8, 0.56)]


def curve(x):
    """Height and slope of a smooth line through the dots, level at each of them."""
    for (x0, y0), (x1, y1) in zip(DOTS, DOTS[1:]):
        if x0 <= x <= x1:
            t = (x - x0) / (x1 - x0)
            return y0 + (y1 - y0) * t * t * (3 - 2 * t), (y1 - y0) / (x1 - x0) * 6 * t * (1 - t)
    return -9, 0


def foreground(x, y, size):
    # Never thinner than about 1.3 px, and dots clearly larger than the line, so that both survive at 16 px.
    line, dot = max(0.05, 1.2 / size), max(0.08, 1.6 / size)
    if any((x - dx) ** 2 + (y - dy) ** 2 <= dot ** 2 for dx, dy in DOTS): return True
    height, slope = curve(x)
    return DOTS[0][0] <= x <= DOTS[-1][0] and abs(y - height) <= line / 2 * (1 + slope * slope) ** 0.5


def pixels(size, samples=4):
    out = []
    for py in range(size):
        row = []
        for px in range(size):
            tile = ink = 0
            for sy in range(samples):
                for sx in range(samples):
                    x, y = (px + (sx + 0.5) / samples) / size, (py + (sy + 0.5) / samples) / size
                    if inside_rounded(x, y):
                        tile += 1
                        ink += foreground(x, y, size)
            n = samples * samples
            alpha = tile / n
            mix = ink / tile if tile else 0
            rgb = [round(BACK[i] + (FORE[i] - BACK[i]) * mix) for i in range(3)]
            row.append(rgb + [round(alpha * 255)])
        out.append(row)
    return out


def dib(size):
    # Classic 32-bit BGRA frame (bottom-up) plus an empty AND mask: readable by every Windows/.NET loader.
    rows = pixels(size)
    header = struct.pack("<IiiHHIIiiII", 40, size, size * 2, 1, 32, 0, 0, 0, 0, 0, 0)
    body = b"".join(bytes(v for r, g, b, a in row for v in (b, g, r, a)) for row in reversed(rows))
    mask = bytes(((size + 31) // 32) * 4 * size)
    return header + body + mask


def png(size):
    rows = bytearray()
    for row in pixels(size):
        rows.append(0)  # PNG filter: none
        for rgba in row: rows += bytes(rgba)
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data) & 0xFFFFFFFF)
    header = struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0)
    return b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", header) + chunk(b"IDAT", zlib.compress(bytes(rows), 9)) + chunk(b"IEND", b"")


frames = [png(s) if s > 64 else dib(s) for s in SIZES]
offset = 6 + 16 * len(frames)
directory = b""
for size, data in zip(SIZES, frames):
    directory += struct.pack("<BBBBHHII", size % 256, size % 256, 0, 0, 1, 32, len(data), offset)
    offset += len(data)
OUT.write_bytes(struct.pack("<HHH", 0, 1, len(frames)) + directory + b"".join(frames))
OUT.with_suffix(".png").write_bytes(png(256))
print("Icon:", OUT, OUT.stat().st_size, "bytes,", ", ".join(map(str, SIZES)), "px")
