#!/usr/bin/env python3
"""Spike S2 helper: turns 576-px PBM (P4) images into candidate Star Graphic (raster) byte streams for the TSP143.

Standard library only. Run in a throwaway container from the repo root:
  podman run --rm -v "$PWD":/work -w /work docker.io/library/python:3 \
    python -I backend/tests/Fixtures/star/s2_star_streams.py

Writes into backend/tests/Fixtures/star/out/:
  ruler.pbm                       576 px calibration pattern (border, 1-px lines, bars, ruler ticks)
  <image>-<variant>.bin           the raw bytes to send to the printer queue, one file per ending variant
Variants differ only in how the job ends (which command feeds and cuts); the raster lines are identical.
The exact commands are what spike S2 confirms on the real printer (research R11); these are candidates from Star's
Graphic Mode command set, not verified.
"""
from __future__ import annotations

import sys
from pathlib import Path

WIDTH = 576
ROW_BYTES = WIDTH // 8  # 72
ESC = 0x1B

ROOT = Path(__file__).resolve().parent
OUT = ROOT / "out"
# Receipt renderings that cover what the calibration must show: umlauts, euro sign, QR, logo, long lines.
SOURCES = [
    ROOT.parent.parent / "Kilian.Api.UnitTests" / "Receipts" / "Golden" / name
    for name in ("card-sale.pbm", "split-sale.pbm", "start.pbm", "logo-576x200.pbm")
]


def read_pbm(path: Path) -> list[bytes]:
    """Return the rows of a binary PBM (P4) as 72-byte strings; the width must be 576."""
    data = path.read_bytes()
    tokens: list[bytes] = []
    pos = 0
    while len(tokens) < 3:
        while data[pos : pos + 1].isspace():
            pos += 1
        if data[pos : pos + 1] == b"#":
            while data[pos : pos + 1] != b"\n":
                pos += 1
            continue
        start = pos
        while not data[pos : pos + 1].isspace():
            pos += 1
        tokens.append(data[start:pos])
    pos += 1  # the single whitespace after the height
    if tokens[0] != b"P4" or int(tokens[1]) != WIDTH:
        raise SystemExit(f"{path}: need P4 and width {WIDTH}, got {tokens[0]!r} {tokens[1]!r}")
    height = int(tokens[2])
    body = data[pos:]
    if len(body) != ROW_BYTES * height:
        raise SystemExit(f"{path}: unexpected data length")
    return [body[i * ROW_BYTES : (i + 1) * ROW_BYTES] for i in range(height)]


def write_pbm(path: Path, rows: list[bytes]) -> None:
    path.write_bytes(b"P4\n%d %d\n" % (WIDTH, len(rows)) + b"".join(rows))


def row_from(pixels: list[int]) -> bytes:
    out = bytearray(ROW_BYTES)
    for x, v in enumerate(pixels):
        if v:
            out[x // 8] |= 0x80 >> (x % 8)
    return bytes(out)


def ruler_rows() -> list[bytes]:
    """576 px wide test pattern: border, ruler ticks every 10 and 50 px, 1-px lines, half bars."""
    edge = {0, 1, WIDTH - 2, WIDTH - 1}
    solid = row_from([1] * WIDTH)
    blank = row_from([0] * WIDTH)
    border = row_from([1 if x in edge else 0 for x in range(WIDTH)])
    rows: list[bytes] = [solid, solid]
    for height, step in ((24, 50), (12, 10)):
        rows += [row_from([1 if (x % step == 0 or x in edge) else 0 for x in range(WIDTH)])] * height
    rows += [blank] * 8
    # 1-px vertical lines every 8 px (shows dot gaps and scaling)
    rows += [row_from([1 if (x % 8 == 0 or x in edge) else 0 for x in range(WIDTH)])] * 40
    rows += [blank] * 8
    # 1-px horizontal lines every 4 rows
    for i in range(32):
        rows.append(solid if i % 4 == 0 else border)
    # left and right half bars: the right edge must not be cut off
    half = [1 if x < WIDTH // 2 else 0 for x in range(WIDTH)]
    rows += [row_from(half)] * 16
    rows += [row_from([1 - v for v in half])] * 16
    rows += [solid, solid]
    return rows


def raster_stream(rows: list[bytes], ending: str) -> bytes:
    """Star Graphic mode: initialize, enter raster, continuous page, one 'b n1 n2 data' per line, then the ending."""
    out = bytearray()
    out += bytes([ESC, 0x2A, 0x72, 0x52])  # ESC * r R   initialize raster mode
    out += bytes([ESC, 0x2A, 0x72, 0x41])  # ESC * r A   enter raster mode
    out += bytes([ESC, 0x2A, 0x72, 0x50, 0x30, 0x00])  # ESC * r P 0 NUL   page length 0 = continuous
    for row in rows:
        out += bytes([0x62, ROW_BYTES & 0xFF, ROW_BYTES >> 8]) + row  # b n1 n2 data
    if ending == "ff-eject":
        out += bytes([ESC, 0x0C, 0x00])  # ESC FF NUL   form feed / eject (feeds to the cutter and cuts)
        out += bytes([ESC, 0x2A, 0x72, 0x42])  # ESC * r B   quit raster mode
    elif ending == "quit-cut-full":
        out += bytes([ESC, 0x2A, 0x72, 0x42])  # ESC * r B
        out += bytes([ESC, 0x64, 0x02])  # ESC d 2   feed to cutter and full cut
    elif ending == "quit-cut-partial":
        out += bytes([ESC, 0x2A, 0x72, 0x42])  # ESC * r B
        out += bytes([ESC, 0x64, 0x03])  # ESC d 3   feed to cutter and partial cut
    else:
        raise ValueError(ending)
    return bytes(out)


def escpos_stream(rows: list[bytes]) -> bytes:
    """ESC/POS emulation: ESC @, GS v 0 raster bit image in bands of 255 lines, feed, GS V 1 partial cut."""
    out = bytearray([ESC, 0x40])
    for i in range(0, len(rows), 255):
        band = rows[i : i + 255]
        out += bytes([0x1D, 0x76, 0x30, 0x00, ROW_BYTES & 0xFF, ROW_BYTES >> 8, len(band) & 0xFF, len(band) >> 8])
        out += b"".join(band)
    out += bytes([ESC, 0x64, 0x04])  # ESC d 4   feed 4 lines
    out += bytes([0x1D, 0x56, 0x01])  # GS V 1   partial cut
    return bytes(out)


def starprnt_stream(rows: list[bytes]) -> bytes:
    """StarPRNT/Star line mode: ESC @, ESC GS S 1 raster graphics (unverified parameters), feed, ESC d 3 partial cut."""
    out = bytearray([ESC, 0x40])
    for i in range(0, len(rows), 255):
        band = rows[i : i + 255]
        out += bytes([ESC, 0x1D, 0x53, 0x01, ROW_BYTES & 0xFF, ROW_BYTES >> 8, len(band) & 0xFF, len(band) >> 8, 0x00, 0x00])
        out += b"".join(band)
    out += bytes([ESC, 0x64, 0x03])
    return bytes(out)


def main() -> int:
    OUT.mkdir(exist_ok=True)
    images: dict[str, list[bytes]] = {}
    ruler = ruler_rows()
    write_pbm(OUT / "ruler.pbm", ruler)
    images["ruler"] = ruler
    for source in SOURCES:
        if source.exists():
            images[source.stem] = read_pbm(source)
        else:
            print(f"skipped (missing): {source}")
    for name, rows in images.items():
        for ending in ("ff-eject", "quit-cut-full", "quit-cut-partial"):
            target = OUT / f"{name}-{ending}.bin"
            target.write_bytes(raster_stream(rows, ending))
            print(f"{target.relative_to(ROOT)}  {len(rows)} lines  {target.stat().st_size} bytes")
        for variant, data in (("escpos-cut", escpos_stream(rows)), ("starprnt-cut", starprnt_stream(rows))):
            target = OUT / f"{name}-{variant}.bin"
            target.write_bytes(data)
            print(f"{target.relative_to(ROOT)}  {len(rows)} lines  {target.stat().st_size} bytes")
    return 0


if __name__ == "__main__":
    sys.exit(main())
