"""Reads the DataMatrix of a printed label PDF page (MM-BR-918) without an image or barcode library.

The label PDF draws the symbol as vector squares, one per dark module (inline SVG of the label sheet). The reader walks
the page content stream with pypdf, keeps the dark filled squares, lays them on the module grid and decodes the ECC 200
symbol: the module placement of ISO/IEC 16022 and the encodation modes ASCII, C40, Text, X12, EDIFACT and Base 256.
The drawing has no damage, so the error correction codewords are not checked; a wrong grid fails the finder pattern
check or the decoding instead.
"""

from __future__ import annotations

from collections import Counter
from collections.abc import Iterator
from typing import Any

from pypdf import PageObject
from pypdf.generic import ContentStream

Matrix = tuple[float, float, float, float, float, float]
Box = tuple[float, float, float, float]  # x0, y0, x1, y1 in page space

_IDENTITY: Matrix = (1.0, 0.0, 0.0, 1.0, 0.0, 0.0)
_FILLS = {b"f", b"F", b"f*", b"B", b"B*", b"b", b"b*"}

# Square ECC 200 symbols: size -> (data regions per side, data codewords, interleaved blocks)
_SYMBOLS = {
    10: (1, 3, 1),
    12: (1, 5, 1),
    14: (1, 8, 1),
    16: (1, 12, 1),
    18: (1, 18, 1),
    20: (1, 22, 1),
    22: (1, 30, 1),
    24: (1, 36, 1),
    26: (1, 44, 1),
    32: (2, 62, 1),
    36: (2, 86, 1),
    40: (2, 114, 1),
    44: (2, 144, 1),
    48: (2, 174, 1),
    52: (2, 204, 2),
    64: (4, 280, 2),
    72: (4, 368, 4),
    80: (4, 456, 4),
    88: (4, 576, 4),
    96: (4, 696, 4),
    104: (4, 816, 6),
    120: (6, 1050, 6),
    132: (6, 1304, 8),
}

_C40_SHIFT2 = "!\"#$%&'()*+,-./:;<=>?@[\\]^_"
_TEXT_SHIFT3 = "`ABCDEFGHIJKLMNOPQRSTUVWXYZ{|}~\x7f"
_GS = "\x1d"


class DataMatrixError(Exception):
    """The page has no readable DataMatrix."""


def read_datamatrix(page: PageObject) -> str:
    """The text of the one DataMatrix drawn on the page."""
    return decode_modules(module_grid(page))


def module_grid(page: PageObject) -> list[list[bool]]:
    """The symbol's modules (True = dark), top row first, from the dark filled squares of the page."""
    boxes = [b for b in _filled_boxes(page) if b[2] - b[0] > 0 and b[3] - b[1] > 0]
    if not boxes:
        raise DataMatrixError("No filled shape on the page")
    sides = Counter(round(min(b[2] - b[0], b[3] - b[1]), 2) for b in boxes)
    module = sides.most_common(1)[0][0]
    squares = [b for b in boxes if _near(b[2] - b[0], module) and _near(b[3] - b[1], module)]
    left = min(b[0] for b in squares)
    top = max(b[3] for b in squares)
    cells = {(round((top - b[3]) / module), round((b[0] - left) / module)) for b in squares}
    size = max(r for r, _ in cells) + 1
    if size != max(c for _, c in cells) + 1:
        raise DataMatrixError(f"The modules do not make a square ({len(cells)} squares)")
    return [[(r, c) in cells for c in range(size)] for r in range(size)]


def decode_modules(grid: list[list[bool]]) -> str:
    """Decodes a square ECC 200 symbol given as its modules with the finder pattern, top row first."""
    size = len(grid)
    if size not in _SYMBOLS:
        raise DataMatrixError(f"No square ECC 200 symbol has {size} modules a side")
    regions, data_words, blocks = _SYMBOLS[size]
    if not (all(row[0] for row in grid) and all(grid[-1])):
        raise DataMatrixError("The L finder pattern (left column, bottom row) is not dark")
    codewords = _read_codewords(_mapping_matrix(grid, regions))
    data = [0] * data_words
    for i in range(data_words):
        # Interleaved blocks: block b holds codewords b, b + blocks, ... of the data stream
        data[i] = codewords[(i % blocks) + (i // blocks) * blocks]
    return _decode(data)


# PDF content -----------------------------------------------------------------------------------------------------


def _near(value: float, module: float) -> bool:
    return abs(value - module) <= module * 0.2


def _multiply(m: Matrix, n: Matrix) -> Matrix:
    """m then n (PDF order: a point p goes to p x m x n)."""
    a, b, c, d, e, f = m
    a2, b2, c2, d2, e2, f2 = n
    return (
        a * a2 + b * c2,
        a * b2 + b * d2,
        c * a2 + d * c2,
        c * b2 + d * d2,
        e * a2 + f * c2 + e2,
        e * b2 + f * d2 + f2,
    )


def _apply(m: Matrix, x: float, y: float) -> tuple[float, float]:
    a, b, c, d, e, f = m
    return a * x + c * y + e, b * x + d * y + f


def _is_dark(color: tuple[float, ...]) -> bool:
    if len(color) == 1:  # gray
        return color[0] < 0.5
    if len(color) == 3:  # RGB
        return sum(color) / 3 < 0.5
    if len(color) == 4:  # CMYK
        return color[3] > 0.5 or sum(color[:3]) / 3 > 0.5
    return True


def _filled_boxes(page: PageObject) -> list[Box]:
    resources = page.get("/Resources")
    contents = page.get_contents()
    if contents is None:
        return []
    return list(_walk(ContentStream(contents, page.pdf), resources, _IDENTITY))


def _walk(stream: ContentStream, resources: Any, start: Matrix) -> Iterator[Box]:
    ctm = start
    color: tuple[float, ...] = (0.0,)
    stack: list[tuple[Matrix, tuple[float, ...]]] = []
    subpaths: list[list[tuple[float, float]]] = []
    for operands, op in stream.operations:
        nums = [float(x) for x in operands if isinstance(x, int | float) or hasattr(x, "as_numeric")]
        if op == b"q":
            stack.append((ctm, color))
        elif op == b"Q":
            if stack:
                ctm, color = stack.pop()
        elif op == b"cm" and len(nums) == 6:
            ctm = _multiply(tuple(nums), ctm)  # type: ignore[arg-type]
        elif op in (b"g", b"rg", b"k", b"sc", b"scn") and nums:
            color = tuple(nums)
        elif op == b"m" and len(nums) == 2:
            subpaths.append([_apply(ctm, *nums)])
        elif op == b"l" and len(nums) == 2 and subpaths:
            subpaths[-1].append(_apply(ctm, *nums))
        elif op in (b"c", b"v", b"y") and subpaths:
            subpaths[-1].extend(_apply(ctm, nums[i], nums[i + 1]) for i in range(0, len(nums) - 1, 2))
        elif op == b"re" and len(nums) == 4:
            x, y, w, h = nums
            subpaths.append(
                [_apply(ctm, x, y), _apply(ctm, x + w, y), _apply(ctm, x + w, y + h), _apply(ctm, x, y + h)]
            )
        elif op in _FILLS or op in (b"n", b"S", b"s"):
            if op in _FILLS and _is_dark(color):
                for points in subpaths:
                    xs = [p[0] for p in points]
                    ys = [p[1] for p in points]
                    yield (min(xs), min(ys), max(xs), max(ys))
            subpaths = []
        elif op == b"Do" and operands:
            yield from _form(operands[0], resources, ctm)


def _form(name: Any, resources: Any, ctm: Matrix) -> Iterator[Box]:
    """A Form XObject drawn with Do: its content under its /Matrix and the current CTM."""
    if resources is None:
        return
    xobjects = resources.get_object().get("/XObject")
    if xobjects is None:
        return
    xobject = xobjects.get_object().get(name)
    if xobject is None:
        return
    xobject = xobject.get_object()
    if xobject.get("/Subtype") != "/Form":
        return
    matrix = tuple(float(x) for x in xobject.get("/Matrix", _IDENTITY))
    inner = _multiply(matrix, ctm)  # type: ignore[arg-type]
    yield from _walk(ContentStream(xobject, None), xobject.get("/Resources", resources), inner)


# ECC 200 module placement ----------------------------------------------------------------------------------------


def _mapping_matrix(grid: list[list[bool]], regions: int) -> list[list[bool]]:
    """The data modules without the finder and clock patterns of each data region."""
    region = len(grid) // regions - 2
    rows = regions * region
    out = [[False] * rows for _ in range(rows)]
    for r in range(rows):
        sr = (r // region) * (region + 2) + 1 + r % region
        for c in range(rows):
            sc = (c // region) * (region + 2) + 1 + c % region
            out[r][c] = grid[sr][sc]
    return out


def _read_codewords(m: list[list[bool]]) -> list[int]:
    nrow = ncol = len(m)
    seen = [[False] * ncol for _ in range(nrow)]

    def module(row: int, col: int) -> int:
        if row < 0:
            row += nrow
            col += 4 - ((nrow + 4) & 7)
        if col < 0:
            col += ncol
            row += 4 - ((ncol + 4) & 7)
        if row >= nrow:
            row -= nrow
        seen[row][col] = True
        return 1 if m[row][col] else 0

    def word(cells: list[tuple[int, int]]) -> int:
        value = 0
        for r, c in cells:
            value = (value << 1) | module(r, c)
        return value

    def utah(r: int, c: int) -> int:
        return word(
            [(r - 2, c - 2), (r - 2, c - 1), (r - 1, c - 2), (r - 1, c - 1), (r - 1, c), (r, c - 2), (r, c - 1), (r, c)]
        )

    n, k = nrow, ncol
    corner1 = [(n - 1, 0), (n - 1, 1), (n - 1, 2), (0, k - 2), (0, k - 1), (1, k - 1), (2, k - 1), (3, k - 1)]
    corner2 = [(n - 3, 0), (n - 2, 0), (n - 1, 0), (0, k - 4), (0, k - 3), (0, k - 2), (0, k - 1), (1, k - 1)]
    corner3 = [(n - 1, 0), (n - 1, k - 1), (0, k - 3), (0, k - 2), (0, k - 1), (1, k - 3), (1, k - 2), (1, k - 1)]
    corner4 = [(n - 3, 0), (n - 2, 0), (n - 1, 0), (0, k - 2), (0, k - 1), (1, k - 1), (2, k - 1), (3, k - 1)]

    result: list[int] = []
    row, col = 4, 0
    done = [False, False, False, False]
    while True:
        if row == nrow and col == 0 and not done[0]:
            result.append(word(corner1))
            row, col, done[0] = row - 2, col + 2, True
        elif row == nrow - 2 and col == 0 and (ncol & 3) != 0 and not done[1]:
            result.append(word(corner2))
            row, col, done[1] = row - 2, col + 2, True
        elif row == nrow + 4 and col == 2 and (ncol & 7) == 0 and not done[2]:
            result.append(word(corner3))
            row, col, done[2] = row - 2, col + 2, True
        elif row == nrow - 2 and col == 0 and (ncol & 7) == 4 and not done[3]:
            result.append(word(corner4))
            row, col, done[3] = row - 2, col + 2, True
        else:
            while True:  # up and to the right
                if row < nrow and col >= 0 and not seen[row][col]:
                    result.append(utah(row, col))
                row, col = row - 2, col + 2
                if not (row >= 0 and col < ncol):
                    break
            row, col = row + 1, col + 3
            while True:  # down and to the left
                if row >= 0 and col < ncol and not seen[row][col]:
                    result.append(utah(row, col))
                row, col = row + 2, col - 2
                if not (row < nrow and col >= 0):
                    break
            row, col = row + 3, col + 1
        if not (row < nrow or col < ncol):
            break
    return result


# ECC 200 encodation ----------------------------------------------------------------------------------------------


def _decode(data: list[int]) -> str:
    out: list[str] = []
    i = 0
    upper = False
    while i < len(data):
        cw = data[i]
        i += 1
        if cw == 0:
            raise DataMatrixError("Codeword 0 in ASCII mode")
        if cw <= 128:
            out.append(chr(cw - 1 + (128 if upper else 0)))
            upper = False
        elif cw == 129:  # pad: end of data
            break
        elif cw <= 229:
            out.append(f"{cw - 130:02d}")
        elif cw in (230, 239):
            i = _decode_c40_text(data, i, out, text=cw == 239)
        elif cw == 231:
            i = _decode_base256(data, i, out)
        elif cw == 232:
            out.append(_GS)
        elif cw == 235:
            upper = True
        elif cw == 238:
            i = _decode_x12(data, i, out)
        elif cw == 240:
            i = _decode_edifact(data, i, out)
        elif cw in (233, 234, 236, 237, 241):
            raise DataMatrixError(f"Unsupported codeword {cw}")
        else:
            raise DataMatrixError(f"Invalid ASCII codeword {cw}")
    return "".join(out)


def _triples(data: list[int], i: int) -> Iterator[tuple[int, list[int]]]:
    """C40, Text and X12 values, three per codeword pair, until the unlatch 254 or the end.

    Yields (index after the pair, values).
    """
    while i + 1 < len(data) and data[i] != 254:
        v = (data[i] << 8) + data[i + 1] - 1
        i += 2
        yield i, [v // 1600, (v // 40) % 40, v % 40]


def _decode_c40_text(data: list[int], i: int, out: list[str], text: bool) -> int:
    shift = 0
    upper = False
    end = i
    for after, values in _triples(data, i):
        end = after
        for v in values:
            ch: str | None = None
            if shift == 0:
                if v < 3:
                    shift = v + 1
                    continue
                if v == 3:
                    ch = " "
                elif v < 14:
                    ch = chr(ord("0") + v - 4)
                else:
                    ch = chr((ord("a") if text else ord("A")) + v - 14)
            elif shift == 1:
                ch = chr(v)
            elif shift == 2:
                if v < 27:
                    ch = _C40_SHIFT2[v]
                elif v == 27:
                    ch = _GS
                elif v == 30:
                    upper = True
                else:
                    raise DataMatrixError(f"Invalid shift 2 value {v}")
            else:
                if text:
                    if v >= len(_TEXT_SHIFT3):
                        raise DataMatrixError(f"Invalid Text shift 3 value {v}")
                    ch = _TEXT_SHIFT3[v]
                else:
                    ch = chr(v + 96)
            shift = 0
            if ch is not None:
                out.append(chr(ord(ch) + 128) if upper else ch)
                upper = False
    return _after_triples(data, end)


def _decode_x12(data: list[int], i: int, out: list[str]) -> int:
    end = i
    for after, values in _triples(data, i):
        end = after
        for v in values:
            if v == 0:
                out.append("\r")
            elif v == 1:
                out.append("*")
            elif v == 2:
                out.append(">")
            elif v == 3:
                out.append(" ")
            elif v < 14:
                out.append(chr(ord("0") + v - 4))
            else:
                out.append(chr(ord("A") + v - 14))
    return _after_triples(data, end)


def _after_triples(data: list[int], i: int) -> int:
    """Skips the unlatch 254 that ends a C40, Text or X12 segment."""
    return i + 1 if i < len(data) and data[i] == 254 else i


def _decode_edifact(data: list[int], i: int, out: list[str]) -> int:
    bits = "".join(f"{cw:08b}" for cw in data[i:])
    pos = 0
    while pos + 6 <= len(bits):
        v = int(bits[pos : pos + 6], 2)
        pos += 6
        if v == 0x1F:  # unlatch: back to ASCII at the next codeword
            break
        out.append(chr(v if v & 0x20 else v | 0x40))
    return i + (pos + 7) // 8


def _decode_base256(data: list[int], i: int, out: list[str]) -> int:
    def unrandomize(index: int) -> int:
        position = index + 1  # 1-based codeword position in the symbol
        value = data[index] - ((149 * position) % 255 + 1)
        return value if value >= 0 else value + 256

    d1 = unrandomize(i)
    i += 1
    if d1 == 0:
        count = len(data) - i
    elif d1 < 250:
        count = d1
    else:
        count = 250 * (d1 - 249) + unrandomize(i)
        i += 1
    for _ in range(count):
        out.append(chr(unrandomize(i)))
        i += 1
    return i
