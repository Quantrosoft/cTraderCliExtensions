"""add_license_headers.py - prepends the Quantrosoft MIT licence header to every source file of this repository that
does not carry it yet (.cs, .py, .cmd). Idempotent: a file whose first 30 lines already contain "MIT License" is left
alone. The WfoCore submodule is skipped (its files carry the header in their own repository). Run from anywhere:

    py -3.13 deploy\add_license_headers.py [--check] [--root <folder>]

--check only lists the files without a header and exits 1 if there are any. --root treats another folder as the
repository root (used once for the WfoCore repository, whose files are committed there).
"""
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent
if "--root" in sys.argv[1:]:
    REPO = Path(sys.argv[sys.argv.index("--root") + 1]).resolve()
YEAR = "2026"
TEXT = [
    "MIT License",
    "",
    f"Copyright (c) {YEAR} Quantrosoft Pte. Ltd.",
    "",
    "Permission is hereby granted, free of charge, to any person obtaining a copy",
    "of this software and associated documentation files (the \"Software\"), to deal",
    "in the Software without restriction, including without limitation the rights",
    "to use, copy, modify, merge, publish, distribute, sublicense, and/or sell",
    "copies of the Software, and to permit persons to whom the Software is",
    "furnished to do so, subject to the following conditions:",
    "",
    "The above copyright notice and this permission notice shall be included in all",
    "copies or substantial portions of the Software.",
    "",
    "THE SOFTWARE IS PROVIDED \"AS IS\", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR",
    "IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,",
    "FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE",
    "AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER",
    "LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,",
    "OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE",
    "SOFTWARE.",
]
PREFIX = {".cs": "// ", ".py": "# ", ".cmd": "REM "}
SKIP_DIRS = {"WfoCore", "bin", "obj", ".git", "dist"}


def header(ext: str) -> str:
    p = PREFIX[ext]
    return "".join((p + line).rstrip() + "\n" for line in TEXT) + "\n"


def wants_header(path: Path) -> bool:
    return path.suffix.lower() in PREFIX and not (SKIP_DIRS & set(path.relative_to(REPO).parts[:-1]))


def has_header(text: str) -> bool:
    return "MIT License" in "\n".join(text.splitlines()[:30])


def main() -> int:
    check = "--check" in sys.argv[1:]
    missing = []
    for path in sorted(REPO.rglob("*")):
        if not path.is_file() or not wants_header(path):
            continue
        raw = path.read_bytes()
        text = raw.decode("utf-8-sig")
        if has_header(text):
            continue
        missing.append(path)
        if check:
            continue
        nl = "\r\n" if b"\r\n" in raw else "\n"
        body = text
        lead = ""
        # a .py file may start with a shebang or an encoding line that must stay first
        if path.suffix.lower() == ".py" and body.startswith("#!"):
            first, _, rest = body.partition("\n")
            lead, body = first + "\n", rest
        # a .cmd file keeps "@echo off" as its first line
        if path.suffix.lower() == ".cmd" and body.lower().startswith("@echo off"):
            first, _, rest = body.partition("\n")
            lead, body = first + "\n", rest
        new = (lead + header(path.suffix.lower()) + body).replace("\r\n", "\n").replace("\n", nl)
        path.write_bytes(new.encode("utf-8"))
        print(f"header added: {path.relative_to(REPO)}")
    if check:
        for p in missing:
            print(f"no header: {p.relative_to(REPO)}")
        return 1 if missing else 0
    print(f"{len(missing)} file(s) updated")
    return 0


if __name__ == "__main__":
    sys.exit(main())
