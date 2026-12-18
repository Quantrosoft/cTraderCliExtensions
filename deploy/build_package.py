# MIT License
#
# Copyright (c) 2026 Quantrosoft Pte. Ltd.
#
# Permission is hereby granted, free of charge, to any person obtaining a copy
# of this software and associated documentation files (the "Software"), to deal
# in the Software without restriction, including without limitation the rights
# to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
# copies of the Software, and to permit persons to whom the Software is
# furnished to do so, subject to the following conditions:
#
# The above copyright notice and this permission notice shall be included in all
# copies or substantial portions of the Software.
#
# THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
# IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
# FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
# AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
# LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
# OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
# SOFTWARE.

r"""build_package.py - builds the cTraderCliExtensions binary package from a clean checkout.

    py -3.13 deploy\build_package.py [--dest <folder>] [--allow-dirty] [--no-build]

Steps:
  1. the repository and its WfoCore submodule must be clean unless --allow-dirty; their commits are written into
     VERSION.txt, so the package always names the source it was built from;
  2. dotnet build cTraderWfo\cTraderWfo.csproj -c Release (skipped with --no-build);
  3. docs\UserManual.md (English - the only manual, in the repository and in the package) -> HTML (python-markdown) ->
     UserManual_cTraderCliExtensions.pdf (Chrome headless, its own temporary profile);
  4. copy into --dest: ctrader-wfo.cmd, README.txt, CLAUDE.md (= deploy\PACKAGE_CLAUDE.md), the PDF, and
     cTraderWfo\ with ctrader-wfo.exe, its .config and the DLLs it loads (no .pdb);
  5. write VERSION.txt and SHA256SUMS.txt; files of a previous package that are no longer part of it are removed (only
     files listed in the old SHA256SUMS.txt - nothing else in --dest is touched).
Default --dest: <repo>\dist\cTraderCliExtensions (gitignored); any other folder is passed explicitly.
"""
import argparse
import datetime as dt
import hashlib
import os
import re
import shutil
import subprocess
import sys
import tempfile
from pathlib import Path

REPO = Path(__file__).resolve().parent.parent
LIB = REPO / "WfoCore"          # the WfoCore submodule (github.com/Quantrosoft/WfoCore)
TOOL_DIR = REPO / "cTraderWfo"
OUT = TOOL_DIR / "bin" / "Release" / "net48"
CHROME = Path(r"C:\Program Files\Google\Chrome\Application\chrome.exe")
DEFAULT_DEST = REPO / "dist" / "cTraderCliExtensions"
PDF_EN = "UserManual_cTraderCliExtensions.pdf"
TESTED_CLI_SOURCE = TOOL_DIR / "TestedCliVersions.cs"   # the tool's own list of tested CLI versions


def tested_cli() -> str:
    """The cTrader CLI versions the tool checks against at start: every quoted x.y.z.w in TestedCliVersions.cs, so
    VERSION.txt and the tool's warning can never name different versions."""
    versions = re.findall(r'"(\d+\.\d+\.\d+\.\d+)"', TESTED_CLI_SOURCE.read_text(encoding="utf-8"))
    if not versions:
        raise SystemExit(f"no tested CLI versions found in {TESTED_CLI_SOURCE}")
    return ", ".join(versions)

CSS = """
@page { size: A4; margin: 18mm 16mm 18mm 16mm; }
body { font-family: "Segoe UI", Arial, sans-serif; font-size: 10.5pt; line-height: 1.4; color: #111; }
h1 { font-size: 20pt; margin: 0 0 6pt 0; } h2 { font-size: 14pt; margin: 16pt 0 6pt 0; border-bottom: 1px solid #999; }
h3 { font-size: 11.5pt; margin: 12pt 0 4pt 0; }
table { border-collapse: collapse; margin: 6pt 0 10pt 0; width: 100%; page-break-inside: auto; }
th, td { border: 1px solid #aaa; padding: 3pt 5pt; vertical-align: top; font-size: 9.5pt; } th { background: #eee; text-align: left; }
tr { page-break-inside: avoid; }
code { font-family: Consolas, monospace; font-size: 9pt; background: #f3f3f3; padding: 0 2pt; }
pre { background: #f3f3f3; border: 1px solid #ddd; padding: 6pt; font-size: 8.5pt; white-space: pre-wrap; page-break-inside: avoid; }
pre code { background: none; padding: 0; }
hr { border: 0; border-top: 1px solid #999; }
"""


def run(cmd, cwd=None):
    p = subprocess.run(cmd, cwd=cwd, capture_output=True, text=True)
    if p.returncode != 0:
        raise SystemExit(f"{' '.join(map(str, cmd))} -> exit {p.returncode}\n{p.stdout}\n{p.stderr}")
    return p.stdout.strip()


def git_state(path: Path):
    sha = run(["git", "-C", str(path), "rev-parse", "HEAD"])
    dirty = run(["git", "-C", str(path), "status", "--short"])
    return sha, dirty


def sha256(p: Path) -> str:
    h = hashlib.sha256()
    with p.open("rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()


def build_pdf(md_path: Path, pdf_path: Path):
    import markdown  # python-markdown 3.x
    html_body = markdown.markdown(md_path.read_text(encoding="utf-8"), extensions=["tables", "fenced_code"])
    html = "<!doctype html><html><head><meta charset=\"utf-8\"><title>cTraderCliExtensions</title><style>" + CSS + \
           "</style></head><body>" + html_body + "</body></html>"
    if not CHROME.exists():
        raise SystemExit(f"Chrome not found for the PDF: {CHROME}")
    with tempfile.TemporaryDirectory(prefix="TMP_CTWFO_pdf_") as tmp:
        src = Path(tmp) / "manual.html"
        src.write_text(html, encoding="utf-8")
        profile = Path(tmp) / "profile"
        run([str(CHROME), "--headless=new", "--disable-gpu", "--no-first-run", "--no-default-browser-check",
             f"--user-data-dir={profile}", "--no-pdf-header-footer", f"--print-to-pdf={pdf_path}", src.as_uri()])
    if not pdf_path.exists() or pdf_path.stat().st_size < 10_000:
        raise SystemExit(f"PDF not written or too small: {pdf_path}")


def main():
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--dest", type=Path, default=DEFAULT_DEST)
    ap.add_argument("--allow-dirty", action="store_true")
    ap.add_argument("--no-build", action="store_true")
    a = ap.parse_args()

    repo_sha, repo_dirty = git_state(REPO)
    lib_sha, lib_dirty = git_state(LIB)
    if not (LIB / "WfoCore.csproj").exists():
        raise SystemExit(f"WfoCore submodule not checked out: {LIB} - run: git submodule update --init --recursive")
    if (repo_dirty or lib_dirty) and not a.allow_dirty:
        raise SystemExit("uncommitted changes - commit first (or --allow-dirty):\n"
                         + (f"cTraderCliExtensions:\n{repo_dirty}\n" if repo_dirty else "")
                         + (f"WfoCore:\n{lib_dirty}\n" if lib_dirty else ""))

    if not a.no_build:
        out = run(["dotnet", "build", str(TOOL_DIR / "cTraderWfo.csproj"), "-c", "Release", "--nologo", "-v", "minimal",
                   "--disable-build-servers"])
        print(out.splitlines()[-1] if out else "build done")

    exe = OUT / "ctrader-wfo.exe"
    if not exe.exists():
        raise SystemExit(f"not built: {exe}")
    tool_files = [exe, OUT / "ctrader-wfo.exe.config"] + sorted(OUT.glob("*.dll"))

    dest = a.dest
    dest.mkdir(parents=True, exist_ok=True)
    old_list = dest / "SHA256SUMS.txt"
    old_files = set()
    if old_list.exists():
        for line in old_list.read_text(encoding="utf-8").splitlines():
            if "  " in line:
                old_files.add(line.split("  ", 1)[1].strip())

    staged = {}   # relative path -> source
    staged["ctrader-wfo.cmd"] = REPO / "deploy" / "ctrader-wfo.cmd"
    staged["README.txt"] = REPO / "deploy" / "README.txt"
    staged["CLAUDE.md"] = REPO / "deploy" / "PACKAGE_CLAUDE.md"
    for f in tool_files:
        staged["cTraderWfo/" + f.name] = f

    with tempfile.TemporaryDirectory(prefix="TMP_CTWFO_pkg_") as tmp:
        pdf_en = Path(tmp) / PDF_EN
        build_pdf(REPO / "docs" / "UserManual.md", pdf_en)
        staged[PDF_EN] = pdf_en

        for rel, src in staged.items():
            target = dest / rel
            target.parent.mkdir(parents=True, exist_ok=True)
            part = target.with_name(target.name + ".part")
            shutil.copyfile(src, part)
            os.replace(part, target)

    tool_version = run(["powershell", "-NoProfile", "-Command", f"(Get-Item '{exe}').VersionInfo.FileVersion"])
    wfocore = OUT / "WfoCore.dll"
    wfocore_version = run(["powershell", "-NoProfile", "-Command", f"(Get-Item '{wfocore}').VersionInfo.FileVersion"])
    version = (
        "cTraderCliExtensions - binary package\n"
        "=====================================\n"
        f"ctrader-wfo        {tool_version}\n"
        f"WfoCore            {wfocore_version} (github.com/Quantrosoft/WfoCore {lib_sha[:10]})\n"
        f"source             github.com/Quantrosoft/cTraderCliExtensions {repo_sha[:10]}"
        + (" (uncommitted changes)" if repo_dirty or lib_dirty else "") + "\n"
        f"tested with        cTrader ctrader-cli {tested_cli()}\n"
        f"built              {dt.datetime.now().strftime('%Y-%m-%d %H:%M')} local, {os.environ.get('COMPUTERNAME', '?')}\n"
        "license            MIT, Copyright (c) 2026 Quantrosoft Pte. Ltd.\n"
    )
    (dest / "VERSION.txt").write_text(version, encoding="utf-8")

    new_files = set(staged.keys()) | {"VERSION.txt"}
    for rel in sorted(old_files - new_files):
        p = dest / rel
        if p.is_file():
            p.unlink()
            print(f"removed from the package: {rel}")

    lines = [f"{sha256(dest / rel)}  {rel}" for rel in sorted(new_files)]
    (dest / "SHA256SUMS.txt").write_text("\n".join(lines) + "\n", encoding="utf-8")
    print(f"package: {dest} ({len(new_files)} files + SHA256SUMS.txt)")
    print(version)


if __name__ == "__main__":
    sys.exit(main())
