"""Consistent file names for generated art and review reports."""
from __future__ import annotations

import re
import unicodedata
from pathlib import PurePosixPath


def pascal_name(value: str) -> str:
    if re.fullmatch(r"[A-Z][A-Za-z0-9]*(?:\.[A-Z][A-Za-z0-9]*)*", value):
        return value
    ascii_name = unicodedata.normalize("NFKD", value).encode("ascii", "ignore").decode()
    acronyms = {"ui": "UI", "ai": "AI", "p2p": "P2P", "sdf": "SDF"}
    words = re.findall(r"[A-Za-z0-9]+", ascii_name)
    name = "".join(acronyms.get(word.lower(), word[:1].upper() + word[1:]) for word in words)
    if not name:
        raise ValueError(f"File name has no usable characters: {value!r}")
    return "Frame" + name if name[0].isdigit() else name


def file_name(value: str) -> str:
    path = PurePosixPath(str(value).replace("\\", "/"))
    if path.name == "requirements.txt":
        return str(path)
    return str(path.with_name(pascal_name(path.stem) + path.suffix))
