"""
Checks Based's staff chatter packs (Chatter/en/*.json and the translations in Chatter/<lang>/*.json) without the game.

    python Based/tests/chatter-lines.py [--min 600] [--langs de,es,fr,it,ja,pt,zh]

PASS or FAIL per check: valid JSON, unique keys, 60 characters at most, known triggers, facts, moods and
placeholders, replies that exist and are marked as replies, no dash other than "-", at least --min lines, and per
language: every key translated, the same placeholders, no extra keys.
"""
import argparse
import glob
import json
import os
import re
import sys

ROOT = os.path.normpath(os.path.join(os.path.dirname(os.path.abspath(__file__)), ".."))
DOC = os.path.join(ROOT, "docs", "staff-chatter.md")
TRIGGERS = {"enter", "return", "arrive", "look", "stare", "linger", "pair", "work", "pay", "delivery", "build",
            "harvest", "rankup", "newmix", "arrested",
            "watch.notice", "watch.address", "watch.group", "watch.busy", "watch.show", "watch.joke", "watch.long",
            "watch.relief", "watch.weapon", "watch.duo"}
MOODS = {"bragger", "grumbler", "chiller", "nerd"}
PLACEHOLDER = re.compile(r"\{([a-z]+)\}")
MAX_LEN = 60


def doc_vocabulary():
    """Facts and placeholders as the doc lists them, so code, doc and packs cannot drift apart."""
    with open(DOC, encoding="utf-8") as handle:
        text = handle.read()
    facts_part = text.split("## Facts", 1)[1].split("## Placeholders", 1)[0]
    holders_part = text.split("## Placeholders", 1)[1].split("## API", 1)[0]
    facts = set()
    for row in facts_part.splitlines():
        if row.startswith("| `"):
            facts.update(re.findall(r"`([a-z0-9.]+)`", row.split("|")[1]))
    holders = set(re.findall(r"`\{([a-z]+)\}`", holders_part))
    return facts, holders


class Report:
    def __init__(self):
        self.results = []

    def check(self, name, ok, detail=""):
        self.results.append((name, ok, detail))
        print("%s  %s%s" % ("PASS" if ok else "FAIL", name, ("  - " + str(detail)[:400]) if detail and not ok else (("  - " + str(detail)) if detail else "")))

    def done(self):
        failed = [r for r in self.results if not r[1]]
        print("\n===== %d PASS, %d FAIL" % (len(self.results) - len(failed), len(failed)))
        return 1 if failed else 0


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--min", type=int, default=600)
    parser.add_argument("--langs", default="de,es,fr,it,ja,pt,zh")
    parser.add_argument("--skip-translations", action="store_true")
    args = parser.parse_args()
    for stream in (sys.stdout, sys.stderr):
        stream.reconfigure(encoding="utf-8", errors="replace")
    report = Report()
    facts, holders = doc_vocabulary()
    report.check("doc lists facts and placeholders", len(facts) > 40 and len(holders) > 8, "%d facts, %d placeholders" % (len(facts), len(holders)))

    lines = {}
    bad_json, dupes = [], []
    for path in sorted(glob.glob(os.path.join(ROOT, "Chatter", "en", "*.json"))):
        try:
            with open(path, encoding="utf-8") as handle:
                pack = json.load(handle)
        except Exception as error:
            bad_json.append("%s: %s" % (os.path.basename(path), error))
            continue
        for line in pack.get("lines", []):
            key = line.get("key", "")
            if key in lines:
                dupes.append(key)
            lines[key] = dict(line, _file=os.path.basename(path))
    report.check("English packs are valid JSON", not bad_json, bad_json)
    report.check("keys are unique", not dupes, dupes[:20])
    report.check("at least %d lines" % args.min, len(lines) >= args.min, "%d lines" % len(lines))

    def text_of(line):
        text = line.get("text")
        return text.get("en", "") if isinstance(text, dict) else (text or "")

    problems = {"key": [], "length": [], "trigger": [], "fact": [], "mood": [], "placeholder": [], "reply": [], "dash": [], "empty": []}
    for key, line in lines.items():
        text = text_of(line)
        if not re.fullmatch(r"[a-z0-9]+\.[a-z0-9]+(\.[a-z0-9]+)+", key or ""):
            problems["key"].append(key)
        if not text.strip():
            problems["empty"].append(key)
        if len(text) > MAX_LEN:
            problems["length"].append("%s (%d)" % (key, len(text)))
        for trigger in line.get("on", []) or []:
            if trigger not in TRIGGERS:
                problems["trigger"].append("%s: %s" % (key, trigger))
        for fact in (line.get("when", []) or []) + (line.get("not", []) or []):
            if fact not in facts:
                problems["fact"].append("%s: %s" % (key, fact))
        if line.get("mood") and line["mood"] not in MOODS:
            problems["mood"].append("%s: %s" % (key, line["mood"]))
        for holder in PLACEHOLDER.findall(text):
            if holder not in holders:
                problems["placeholder"].append("%s: {%s}" % (key, holder))
        if text.count("{") != text.count("}") or text.count("{") != len(PLACEHOLDER.findall(text)):
            problems["placeholder"].append("%s: unbalanced braces" % key)
        for reply in line.get("replies", []) or []:
            if reply not in lines:
                problems["reply"].append("%s -> %s missing" % (key, reply))
            elif not lines[reply].get("reply"):
                problems["reply"].append("%s -> %s not marked reply" % (key, reply))
        if "—" in text or "–" in text:
            problems["dash"].append(key)
    report.check("keys follow <mod>.<topic>.<n>", not problems["key"], problems["key"][:20])
    report.check("no empty text", not problems["empty"], problems["empty"][:20])
    report.check("lines have at most %d characters" % MAX_LEN, not problems["length"], problems["length"][:20])
    report.check("triggers are known", not problems["trigger"], problems["trigger"][:20])
    report.check("facts are in the doc", not problems["fact"], problems["fact"][:20])
    report.check("moods are known", not problems["mood"], problems["mood"][:20])
    report.check("placeholders are in the doc", not problems["placeholder"], problems["placeholder"][:20])
    report.check("replies exist and are marked", not problems["reply"], problems["reply"][:20])
    report.check("no long dashes", not problems["dash"], problems["dash"][:20])
    orphans = [k for k, l in lines.items() if l.get("reply") and not any(k in (o.get("replies") or []) for o in lines.values())]
    report.check("every reply line is used", not orphans, orphans[:20])
    spoken = [l for l in lines.values() if not l.get("reply")]
    with_replies = [l for l in spoken if l.get("replies")]
    texts = [text_of(l).lower() for l in lines.values()]
    repeated = sorted({t for t in texts if texts.count(t) > 1})
    report.check("no text repeats", not repeated, repeated[:10])
    print("info  %d spoken lines, %d with replies, %d reply lines, %d files" % (
        len(spoken), len(with_replies), len(lines) - len(spoken), len({l["_file"] for l in lines.values()})))

    if args.skip_translations:
        return report.done()
    for lang in [l for l in args.langs.split(",") if l]:
        table, broken = {}, []
        for path in sorted(glob.glob(os.path.join(ROOT, "Chatter", lang, "*.json"))):
            try:
                with open(path, encoding="utf-8") as handle:
                    table.update(json.load(handle))
            except Exception as error:
                broken.append("%s: %s" % (os.path.basename(path), error))
        report.check("%s: valid JSON" % lang, not broken, broken)
        missing = [k for k in lines if not (table.get(k) or "").strip()]
        extra = [k for k in table if k not in lines]
        report.check("%s: every key translated" % lang, not missing, "%d missing: %s" % (len(missing), missing[:10]))
        report.check("%s: no unknown keys" % lang, not extra, extra[:10])
        holders_off = [k for k in lines if k in table and sorted(PLACEHOLDER.findall(table[k])) != sorted(PLACEHOLDER.findall(text_of(lines[k])))]
        report.check("%s: placeholders kept" % lang, not holders_off, holders_off[:10])
        limit = 40 if lang in ("ja", "zh") else 75
        long = ["%s (%d)" % (k, len(v)) for k, v in table.items() if len(v) > limit]
        report.check("%s: lines stay short (<= %d)" % (lang, limit), not long, long[:10])
        dashes = [k for k, v in table.items() if "—" in v or "–" in v]
        report.check("%s: no long dashes" % lang, not dashes, dashes[:10])
    return report.done()


if __name__ == "__main__":
    sys.exit(main())
