"""Text of a printed PDF for content checks (SD-TS-016): numbers, codes and totals, never layout, fonts or logos.

The text is one line: every run of white space is one space, and the thousands separator between digits is taken out,
so 17,284.00 reads 17284.00. Numbers are found as tokens: digits (and a decimal part) with no digit or dot around them.
"""

from __future__ import annotations

import io
import re
from decimal import Decimal, InvalidOperation

from pypdf import PdfReader

_SPACE = re.compile(r"\s+")
_THOUSANDS = re.compile(r"(?<=\d),(?=\d{3}(?!\d))")
_NUMBER = re.compile(r"(?<![\d.])\d+(?:\.\d+)?(?![\d.])")


def pdf_text(content: bytes) -> str:
    """Text of every page of the PDF, white space made one space, thousands separators between digits removed."""
    reader = PdfReader(io.BytesIO(content))
    text = " ".join(page.extract_text() or "" for page in reader.pages)
    return normalize(text)


def page_texts(content: bytes) -> list[str]:
    """Text of each page of the PDF in page order, made one line as pdf_text does (a label PDF, MM-BR-918)."""
    reader = PdfReader(io.BytesIO(content))
    return [normalize(page.extract_text() or "") for page in reader.pages]


def normalize(text: str) -> str:
    """White space made one space (trimmed), the thousands separator between digits removed."""
    return _THOUSANDS.sub("", _SPACE.sub(" ", text)).strip()


def number_tokens(text: str) -> list[str]:
    """Number tokens as written, in text order: a digit run with an optional decimal part, no digit or dot around it."""
    return _NUMBER.findall(text)


def has_token(text: str, token: str) -> bool:
    """The exact number token is in the text, e.g. "170.00" (a part of 1170.00 or 170.005 does not count)."""
    return token in number_tokens(text)


def has_number(text: str, value: int | str | Decimal) -> bool:
    """A number token of the value in any format (4, 4.0, 4.00). Leading zeros (a document number) skip a token."""
    wanted = Decimal(str(value))
    return any(_value(token) == wanted for token in number_tokens(text))


def first_number_after(text: str, marker: str) -> Decimal | None:
    """The value of the first number token after the first `marker` in the text, or None."""
    at = text.find(marker)
    if at < 0:
        return None
    for token in number_tokens(text[at + len(marker) :]):
        value = _value(token)
        if value is not None:
            return value
    return None


def _value(token: str) -> Decimal | None:
    whole = token.split(".", 1)[0]
    if len(whole) > 1 and whole.startswith("0"):
        return None
    try:
        return Decimal(token)
    except InvalidOperation:
        return None
