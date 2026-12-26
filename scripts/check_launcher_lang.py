#!/usr/bin/env python3
"""Checks the translations of the Perlia window (tools/launcher/Languages.txt).

Each text of the window is written in French in the sources, and this French text is the key to the other languages.
Fails when a text has no translation in one of the languages, when a translation does not have the same {0} values,
or when the file still holds a text that the window no longer uses.

  python scripts/check_launcher_lang.py            # check
  python scripts/check_launcher_lang.py --missing  # print the groups to add to Languages.txt
"""
import html
import re
import sys
from pathlib import Path

LAUNCHER = Path(__file__).resolve().parent.parent / "tools" / "launcher"
STRING = r'"(?:[^"\\\n]|\\.)*"'
CALL = re.compile(rf"\bLang\.(?:T\(|In\([^,()]+,)\s*({STRING}(?:\s*\+\s*{STRING})*)?")
ATTRIBUTE = re.compile(r'\b(?:Text|Content|ToolTip|Title|AutomationProperties\.Name)="([^"{][^"]*)"')
ESCAPES = {"n": "\n", "r": "\r", "t": "\t", '"': '"', "\\": "\\"}


def key(text):
    return text.replace("\u00a0", " ")


def unescape(literal):
    return re.sub(r"\\(u[0-9A-Fa-f]{4}|.)", lambda m: chr(int(m[1][1:], 16)) if len(m[1]) == 5 else ESCAPES[m[1]], literal[1:-1])


def used():
    """The French texts of the sources, each with where it is, and the calls that give something else than a text."""
    texts, wrong = {}, []
    for path in sorted(LAUNCHER.glob("*.cs")):
        source = path.read_text(encoding="utf-8")
        for call in CALL.finditer(source):
            where = f"{path.name}:{source.count(chr(10), 0, call.start()) + 1}"
            if call[1] is None:
                if path.name != "Lang.cs":
                    wrong.append(where)
                continue
            texts.setdefault(key("".join(unescape(part) for part in re.findall(STRING, call[1]))), where)
    source = (LAUNCHER / "Launcher.xaml").read_text(encoding="utf-8")
    for attribute in ATTRIBUTE.finditer(source):
        text = html.unescape(attribute[1])
        if re.search(r"[^\W\d_]{2}", text):  # not the drawings of the icon font
            texts.setdefault(key(text), f"Launcher.xaml:{source.count(chr(10), 0, attribute.start()) + 1}")
    return texts, wrong


def translated():
    """For each French text, its translations by language."""
    groups, french, errors = {}, None, []
    for number, line in enumerate((LAUNCHER / "Languages.txt").read_text(encoding="utf-8").split("\n"), 1):
        if not line or line.startswith("#"):
            continue
        match = re.match(r"([a-z]{2}) (.+)$", line)
        if not match:
            errors.append(f"Languages.txt:{number}: this line has no language")
            continue
        code, text = match[1], match[2].replace("\\n", "\n")
        if code == "fr":
            french = key(text)
            if french in groups:
                errors.append(f"Languages.txt:{number}: this text is there twice: {text!r}")
            groups[french] = {}
        else:
            groups[french][code] = text
    return groups, errors


def main():
    texts, wrong = used()
    groups, errors = translated()
    codes = re.findall(r'"(\w\w)"', re.search(r"Codes = \{(.*?)\}", (LAUNCHER / "Lang.cs").read_text(encoding="utf-8"))[1])[1:]
    # A name or a command that is the same in all languages is listed after "# same:".
    same = {key(line[8:]) for line in (LAUNCHER / "Languages.txt").read_text(encoding="utf-8").split("\n") if line.startswith("# same:")}
    missing = [text for text in texts if text not in groups and text not in same]
    if "--missing" in sys.argv:
        for text in missing:
            line = text.replace("\n", "\\n")
            print("\n".join([f"fr {line}"] + [f"{code} " for code in codes]) + "\n")
        return 0
    errors += [f"{where}: Lang.T needs a text written there, not a value" for where in wrong]
    errors += [f"{texts[text]}: not translated: {text!r}" for text in missing]
    errors += [f"Languages.txt: no longer used: {text!r}" for text in list(groups) + sorted(same) if text not in texts]
    for text, languages in groups.items():
        for code in codes:
            if code not in languages:
                errors.append(f"Languages.txt: not in {code}: {text!r}")
                continue
            values = [sorted(set(re.findall(r"\{\d+\}", each))) for each in (text, languages[code])]
            if values[0] != values[1]:
                errors.append(f"Languages.txt: other values in {code}: {text!r}")
            french = re.sub(r"^ (?=:)", "", text)  # only French has a space before a colon
            for part in (r"^\s*", r"\s*$"):
                if re.search(part, french)[0] != re.search(part, languages[code])[0]:
                    errors.append(f"Languages.txt: other spaces around the text in {code}: {text!r}")
    for error in errors:
        print(error, file=sys.stderr)
    if not errors:
        print(f"{len(groups)} texts, all in {', '.join(codes)}")
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
