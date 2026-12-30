#!/usr/bin/env python3
"""Checks what the documentation cites, so that a renamed symbol, test, file or heading fails the build:

- `Class.Member` of a class of this repository: the class's files name the member,
- `A_TestName`: a test has that name,
- a relative link: its file, and the heading of its anchor, exist,
- (Heading in `docs/page.md`): the page has that heading.

Decision, change and problem records are left out: once approved, they cannot follow a rename.
  python3 -I scripts/ci/check-citations.py
"""

import os
import re
import subprocess
import sys

RECORDS = ("docs/adrs/", "docs/change-records/", "docs/problem-records/", ".agents/", ".claude/", ".github/")


def read(path):
    with open(path, encoding="utf-8") as file:
        return file.read()


def anchor(heading):
    """The anchor that GitHub gives a heading."""
    text = re.sub(r"\[([^\]]*)\]\([^)]*\)", r"\1", heading).lower()
    return re.sub(r"[^\w\- ]", "", text).replace(" ", "-")


def without_code_blocks(text):
    return re.sub(r"^```.*?^```", "", text, flags=re.S | re.M)


def main():
    root = subprocess.run(["git", "rev-parse", "--show-toplevel"], capture_output=True, text=True, check=True)
    os.chdir(root.stdout.strip())
    listed = subprocess.run(["git", "ls-files", "-z", "--cached", "--others", "--exclude-standard"],
                            capture_output=True, text=True, check=True).stdout.split("\0")
    files = sorted(path for path in listed if path and os.path.exists(path))
    pages = {path: without_code_blocks(read(path)) for path in files if path.endswith(".md")}
    headings = {path: re.findall(r"^#+ +(.*?) *$", text, flags=re.M) for path, text in pages.items()}
    # the files of a class: Class.cs and its parts, Class.Part.cs
    classes = {}
    for path in files:
        if path.endswith(".cs"):
            name = os.path.basename(path).split(".")[0]
            classes[name] = classes.get(name, "") + read(path)
    tests = " ".join(read(path) for path in files if path.startswith("tests/") and path.endswith(".cs"))

    errors = []
    for path, text in pages.items():
        if path.startswith(RECORDS):
            continue
        for name, member in re.findall(r"`([A-Z]\w+)\.(\w+)(?:\([^`]*\))?`", text):
            if name in classes and member != "cs" and not re.search(rf"\b{member}\b", classes[name]):
                errors.append((path, f"`{name}.{member}`: {name} has no such member"))
        for test in re.findall(r"`(?:\w+\.)?([A-Z][a-z]\w*_\w+)`", text):
            if not re.search(rf"\b{test}\b", tests):
                errors.append((path, f"`{test}`: no test has that name"))
        for link in re.findall(r"\]\(([^)\s]+)\)", text):
            if re.match(r"[a-z]+:", link):
                continue
            file, _, fragment = link.partition("#")
            target = os.path.normpath(os.path.join(os.path.dirname(path), file)) if file else path
            if not os.path.exists(target):
                errors.append((path, f"{link}: no such file"))
            elif fragment and target in headings and fragment not in map(anchor, headings[target]):
                errors.append((path, f"{link}: no such heading"))
        # one heading, or several (separated by commas), as a heading may hold a comma itself
        for cited, page in re.findall(r"[(;] ?([A-Z][^()`;]+?) in `(docs/[\w/-]+\.md)`", " ".join(text.split())):
            known = headings.get(page, [])
            if cited not in known and any(part not in known for part in re.split(r", (?=[A-Z])", cited)):
                errors.append((path, f"({cited} in `{page}`): no such heading"))

    for path, message in errors:
        print(f"::error file={path}::{message}")
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
