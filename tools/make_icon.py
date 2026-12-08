"""Génère l'icône de Mode Partiel (PNG + ICO) sans bibliothèque externe.
Usage : python3 tools/make_icon.py src/ModePartiel.App/Assets"""
import math, struct, sys, zlib, os

LAVENDER = (184, 166, 240)
LAVENDER_DARK = (111, 88, 196)
MINT = (184, 232, 209)
PEACH = (255, 196, 166)
WHITE = (255, 255, 255)
INK = (46, 41, 64)


def render(size, ss=4):
    n = size * ss
    px = [[(0, 0, 0, 0)] * n for _ in range(n)]
    r_corner = n * 0.22
    cx = cy = n / 2
    clock_r = n * 0.30
    for y in range(n):
        for x in range(n):
            fx, fy = x + 0.5, y + 0.5
            # carré arrondi
            dx = max(r_corner - fx, 0, fx - (n - r_corner))
            dy = max(r_corner - fy, 0, fy - (n - r_corner))
            if dx * dx + dy * dy > r_corner * r_corner:
                continue
            t = fy / n
            col = tuple(int(LAVENDER[i] * (1 - t * 0.25) + LAVENDER_DARK[i] * t * 0.25) for i in range(3))
            d = math.hypot(fx - cx, fy - cy)
            if d <= clock_r + n * 0.035:
                col = WHITE
            if d <= clock_r:
                col = MINT
            # petit bouton du réveil
            if abs(fx - cx) < n * 0.06 and cy - clock_r - n * 0.11 < fy < cy - clock_r:
                col = WHITE
            # aiguilles
            def seg(ax, ay, bx, by, w):
                vx, vy = bx - ax, by - ay
                L = vx * vx + vy * vy
                k = max(0, min(1, ((fx - ax) * vx + (fy - ay) * vy) / L))
                return math.hypot(fx - (ax + k * vx), fy - (ay + k * vy)) <= w
            if seg(cx, cy, cx, cy - clock_r * 0.70, n * 0.035) or seg(cx, cy, cx + clock_r * 0.50, cy + clock_r * 0.18, n * 0.035):
                col = INK
            if d <= n * 0.045:
                col = PEACH
            px[y][x] = col + (255,)
    # réduction (anticrénelage)
    out = bytearray()
    for y in range(size):
        out.append(0)
        for x in range(size):
            acc = [0, 0, 0, 0]
            for j in range(ss):
                for i in range(ss):
                    r, g, b, a = px[y * ss + j][x * ss + i]
                    acc[0] += r * a; acc[1] += g * a; acc[2] += b * a; acc[3] += a
            a = acc[3] / (ss * ss)
            if acc[3]:
                out += bytes((acc[0] // acc[3], acc[1] // acc[3], acc[2] // acc[3], int(round(a))))
            else:
                out += b"\0\0\0\0"
    return bytes(out)


def png(size):
    raw = render(size, 4 if size <= 64 else 2)
    def chunk(t, d):
        c = struct.pack(">I", len(d)) + t + d
        return c + struct.pack(">I", zlib.crc32(t + d) & 0xFFFFFFFF)
    return (b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(raw, 9)) + chunk(b"IEND", b""))


def main(folder):
    os.makedirs(folder, exist_ok=True)
    sizes = [16, 24, 32, 48, 64, 128, 256]
    images = {s: png(s) for s in sizes}
    with open(os.path.join(folder, "icon-256.png"), "wb") as f:
        f.write(images[256])
    header = struct.pack("<HHH", 0, 1, len(sizes))
    offset = 6 + 16 * len(sizes)
    entries, data = b"", b""
    for s in sizes:
        d = images[s]
        entries += struct.pack("<BBBBHHII", s % 256, s % 256, 0, 0, 1, 32, len(d), offset + len(data))
        data += d
    with open(os.path.join(folder, "ModePartiel.ico"), "wb") as f:
        f.write(header + entries + data)


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else ".")
