"""앱 아이콘 생성 (외부 라이브러리 없음).

    python tools/make_icon.py

만드는 파일:
    windows/Clipa/clipa.ico        exe 아이콘 (16~256px)
    macos/Resources/AppIcon.png    .app 아이콘 원본 (1024px, build.sh 가 .icns 로 변환)
    docs/favicon.ico, docs/assets/icon-{64,180,240,512}.png    웹사이트와 README

트레이/메뉴 막대 아이콘은 파일이 아니라 각 앱이 실행 중에 같은 도형을 직접 그린다
(windows/Clipa/App/Tray.cs, macos/Sources/StatusIcon.swift).
"""
import math
import struct
import sys
import zlib
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
BG = (0x2F, 0x6F, 0xED)      # 배경 파랑
FG = (0xFF, 0xFF, 0xFF)


def round_rect(x, y, x0, y0, x1, y1, r):
    qx = abs(x - (x0 + x1) / 2) - ((x1 - x0) / 2 - r)
    qy = abs(y - (y0 + y1) / 2) - ((y1 - y0) / 2 - r)
    ox, oy = max(qx, 0.0), max(qy, 0.0)
    return math.hypot(ox, oy) + min(max(qx, qy), 0.0) - r


def glyph(x, y, state):
    """Tray.cs 의 Inside() 와 같은 도형. state: connected / searching / paused"""
    tab = round_rect(x, y, 0.34, 0.03, 0.66, 0.27, 0.07)
    if tab <= 0:
        return True
    if tab <= 0.065:
        return False
    body = round_rect(x, y, 0.16, 0.14, 0.84, 0.97, 0.12)
    if state == "connected":
        return body <= 0
    if -0.095 <= body <= 0:
        return True
    if state == "paused" and 0.47 <= y <= 0.77:
        return 0.35 <= x <= 0.45 or 0.55 <= x <= 0.65
    return False


def render_glyph(size, state, color, ss=4):
    out = bytearray()
    for py in range(size):
        for px in range(size):
            hit = sum(
                glyph((px + (sx + 0.5) / ss) / size, (py + (sy + 0.5) / ss) / size, state)
                for sy in range(ss) for sx in range(ss)
            )
            out += bytes((*color, hit * 255 // (ss * ss)))
    return bytes(out)


def render_app(size, ss=4):
    """파란 둥근 사각형 위에 흰 클립보드."""
    out = bytearray()
    for py in range(size):
        for px in range(size):
            bg = fg = 0
            for sy in range(ss):
                for sx in range(ss):
                    x, y = (px + (sx + 0.5) / ss) / size, (py + (sy + 0.5) / ss) / size
                    if round_rect(x, y, 0.02, 0.02, 0.98, 0.98, 0.22) <= 0:
                        bg += 1
                        # 글리프를 가운데 62% 영역에 넣는다
                        gx, gy = (x - 0.19) / 0.62, (y - 0.19) / 0.62
                        if 0 <= gx <= 1 and 0 <= gy <= 1 and glyph(gx, gy, "connected"):
                            fg += 1
            n = ss * ss
            if bg == 0:
                out += b"\0\0\0\0"
                continue
            t = fg / bg
            out += bytes((*(round(BG[i] + (FG[i] - BG[i]) * t) for i in range(3)), bg * 255 // n))
    return bytes(out)


def png(size, rgba):
    def chunk(tag, data):
        return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data))
    raw = b"".join(b"\0" + rgba[y * size * 4:(y + 1) * size * 4] for y in range(size))
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


def ico(sizes):
    images = [png(s, render_app(s)) for s in sizes]
    head = struct.pack("<HHH", 0, 1, len(sizes))
    off = 6 + 16 * len(sizes)
    entries = b""
    for s, img in zip(sizes, images):
        entries += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(img), off)
        off += len(img)
    return head + entries + b"".join(images)


if __name__ == "__main__":
    if len(sys.argv) > 1 and sys.argv[1] == "preview":
        # 확인용: 트레이 글리프 3종(16/20/32px)과 앱 아이콘을 크게 늘려 한 장에 담는다
        out = Path(sys.argv[2])
        cell, pad = 128, 8
        tiles = []
        for size in (16, 20, 32):
            for state in ("connected", "searching", "paused"):
                tiles.append((size, render_glyph(size, state, (255, 255, 255))))
        tiles += [(s, render_app(s)) for s in (16, 32, 128)]
        cols = 3
        rows = (len(tiles) + cols - 1) // cols
        W, Hh = cols * (cell + pad) + pad, rows * (cell + pad) + pad
        canvas = bytearray(bytes((0x20, 0x20, 0x20, 255)) * (W * Hh))
        for i, (size, rgba) in enumerate(tiles):
            ox, oy = pad + (i % cols) * (cell + pad), pad + (i // cols) * (cell + pad)
            k = cell // size
            for y in range(size * k):
                for x in range(size * k):
                    s = ((y // k) * size + x // k) * 4
                    a = rgba[s + 3] / 255
                    d = ((oy + y) * W + ox + x) * 4
                    for c in range(3):
                        canvas[d + c] = round(canvas[d + c] * (1 - a) + rgba[s + c] * a)
        # png() 는 정사각형만 쓰므로 여기서는 직접 쓴다
        def chunk(tag, data):
            return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data))
        raw = b"".join(b"\0" + bytes(canvas[y * W * 4:(y + 1) * W * 4]) for y in range(Hh))
        out.write_bytes(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", W, Hh, 8, 6, 0, 0, 0))
                        + chunk(b"IDAT", zlib.compress(raw)) + chunk(b"IEND", b""))
        print("wrote", out)
        sys.exit(0)

    (ROOT / "windows/Clipa/clipa.ico").write_bytes(ico([16, 20, 24, 32, 48, 64, 256]))
    (ROOT / "macos/Resources").mkdir(parents=True, exist_ok=True)
    (ROOT / "macos/Resources/AppIcon.png").write_bytes(png(1024, render_app(1024, ss=2)))
    # 웹사이트(docs/)와 README 에서 쓰는 것
    (ROOT / "docs/assets").mkdir(parents=True, exist_ok=True)
    (ROOT / "docs/favicon.ico").write_bytes(ico([16, 32, 48, 64]))
    for size in (64, 180, 240, 512):
        (ROOT / ("docs/assets/icon-%d.png" % size)).write_bytes(png(size, render_app(size, ss=3)))
    print("wrote windows/Clipa/clipa.ico, macos/Resources/AppIcon.png, docs/favicon.ico, docs/assets/icon-*.png")
