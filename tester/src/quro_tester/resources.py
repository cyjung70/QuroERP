"""Screen texts by resource key (tester/docs/architecture.md "검사 방법": a screen E2E checks the resource key of a
shown message).

The texts come from the Web project's resource files in this repository: SharedResource.resx (ko, the neutral culture)
and SharedResource.en.resx. A screen shows the text of the key, so the check compares the shown text with it.
"""

from __future__ import annotations

import xml.etree.ElementTree as ET
from functools import cache
from pathlib import Path

RESOURCES = Path(__file__).resolve().parents[3] / "src" / "QuroErp.Web" / "Resources"
FILES = {"ko": "SharedResource.resx", "en": "SharedResource.en.resx"}


@cache
def _texts(lang: str) -> dict[str, str]:
    root = ET.parse(RESOURCES / FILES[lang]).getroot()
    return {data.attrib["name"]: data.findtext("value") or "" for data in root.iter("data")}


def resource_text(key: str, lang: str) -> str:
    texts = _texts(lang)
    assert key in texts, f"Resource key {key} is not in {FILES[lang]}"
    return texts[key]
