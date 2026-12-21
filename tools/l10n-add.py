"""Adds player-facing strings to Based's translations: German into UI/Text.cs, the rest into Localization/<lang>.json.

Usage: python tools/l10n-add.py strings.json
strings.json maps each English key to its translations: {"Open your things": {"de": "...", "es": "...", ...}}.
Languages: de es fr it ja pt zh. A key already present is overwritten in the JSON files and left alone in Text.cs.
Prints PASS per language, FAIL (exit 1) when a translation is missing.
"""
import json
import sys
from pathlib import Path

LANGS = ["es", "fr", "it", "ja", "pt", "zh"]
ROOT = Path(__file__).resolve().parent.parent


def cs(s: str) -> str:
    return s.replace("\\", "\\\\").replace('"', '\\"').replace("\n", "\\n")


def main() -> int:
    strings = json.loads(Path(sys.argv[1]).read_text(encoding="utf-8"))
    missing = [(k, lang) for k, v in strings.items() for lang in ["de"] + LANGS if not v.get(lang)]
    if missing:
        for k, lang in missing:
            print(f"FAIL missing {lang} for {k!r}")
        return 1
    text = ROOT / "UI" / "Text.cs"
    src = text.read_text(encoding="utf-8")
    add = "".join(f'        ["{cs(k)}"] = "{cs(v["de"])}",\n' for k, v in strings.items() if f'["{cs(k)}"]' not in src)
    end = src.rindex("    });")
    text.write_text(src[:end] + add + src[end:], encoding="utf-8", newline="\n")
    print(f"PASS de: {add.count(chr(10))} added to UI/Text.cs")
    for lang in LANGS:
        path = ROOT / "Localization" / f"{lang}.json"
        table = json.loads(path.read_text(encoding="utf-8"))
        for k, v in strings.items():
            table[k] = v[lang]
        path.write_text(json.dumps(table, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
        print(f"PASS {lang}: {len(strings)} set, {len(table)} entries")
    return 0


if __name__ == "__main__":
    sys.exit(main())
