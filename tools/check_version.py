#!/usr/bin/env python3
"""Checks that every place that carries the release version agrees.

Usage:
  python -I tools/check_version.py              # all sources agree
  python -I tools/check_version.py --tag v0.3.0 # ... and match this release tag

Exit code 1 with one message per mismatch.
"""
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent

# (file, pattern with one capture group for the version, description)
SOURCES = [
    ("Directory.Build.props", r"<Version>([^<]+)</Version>", "<Version> in Directory.Build.props"),
    ("src/KoikatuMakerMCP.Plugin/Plugin.cs", r'public const string Version = "([^"]+)"', "plugin version constant"),
    ("src/KoikatuMakerMCP.Server/Program.cs", r'Name = "koikatu-maker-mcp", Version = "([^"]+)"', "MCP server version"),
    ("src/KoikatuMakerMCP.Server/PluginSession.cs", r'ClientName = "KoikatuMakerMCP\.Server/([^"]+)"', "server client name"),
    ("CHANGELOG.md", r"^## (\S+)", "latest CHANGELOG.md heading"),
]


def main() -> int:
    args = sys.argv[1:]
    tag = None
    if args[:1] == ["--tag"] and len(args) == 2:
        tag = args[1]
    elif args:
        print(__doc__.strip(), file=sys.stderr)
        return 2

    errors = []
    found = {}
    for rel, pattern, what in SOURCES:
        path = ROOT / rel
        try:
            text = path.read_text(encoding="utf-8")
        except OSError as exc:
            errors.append(f"{rel}: cannot read ({exc.strerror})")
            continue
        match = re.search(pattern, text, re.MULTILINE)
        if not match:
            errors.append(f"{rel}: {what} not found")
            continue
        found[what] = match.group(1)

    expected = found.get("<Version> in Directory.Build.props")
    if expected is not None:
        if not re.fullmatch(r"\d+\.\d+\.\d+", expected):
            errors.append(f"Directory.Build.props: version {expected!r} is not MAJOR.MINOR.PATCH")
        for what, value in found.items():
            if value != expected:
                errors.append(f"{what} is {value!r}, expected {expected!r} from Directory.Build.props")
        if tag is not None and tag != f"v{expected}":
            errors.append(f"tag {tag!r} does not match version {expected!r} (expected v{expected})")

    for error in errors:
        print(f"error: {error}", file=sys.stderr)
    if errors:
        return 1
    print(f"version {expected} is consistent" + (f" with tag {tag}" if tag else ""))
    return 0


if __name__ == "__main__":
    sys.exit(main())
