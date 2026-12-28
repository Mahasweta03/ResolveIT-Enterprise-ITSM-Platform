"""Text normalization."""

import re
import unicodedata

_LIGATURES = str.maketrans({"ﬀ": "ff", "ﬁ": "fi", "ﬂ": "fl", "ﬃ": "ffi", "ﬄ": "ffl"})


def normalize(text: str) -> str:
    """Clean extracted text without changing its meaning. Line breaks are kept."""
    text = text.replace("\r\n", "\n").replace("\r", "\n").replace("\f", "\n\n").replace("\t", " ")
    text = unicodedata.normalize("NFC", text.translate(_LIGATURES))
    # Drops control, invisible formatting (such as soft hyphens) and unpaired surrogate characters.
    text = "".join(c for c in text if c == "\n" or unicodedata.category(c) not in ("Cc", "Cf", "Cs"))
    text = re.sub(r"[^\S\n]+", " ", text)
    text = re.sub(r" ?\n ?", "\n", text)
    # Rejoins words split across lines: "connec-\ntion".
    text = re.sub(r"(?<=[a-z])-\n(?=[a-z])", "", text)
    return re.sub(r"\n{3,}", "\n\n", text).strip()
