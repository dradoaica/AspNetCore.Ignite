#!/usr/bin/env python3
"""Checks what the documentation cites, so that a renamed symbol, test, file or heading fails the build:

- `SomeName` (a class, test class, method, ...): the code names it,
- `Class.Member`: the class has a file here, which names the member,
- `A_TestName`: a test has that name,
- `scripts/file.sh`, and a relative link: the file, and the heading of its anchor, exist,
- (Heading in `docs/page.md`), and `docs/page.md` (Heading): the page has that heading, or one that starts with it.

Decision, change and problem records are left out: once approved, they cannot follow a rename.
  python3 -I scripts/ci/check-citations.py
"""

import os
import re
import subprocess
import sys

RECORDS = ("docs/adrs/", "docs/change-records/", "docs/problem-records/", ".agents/", ".claude/", ".github/")
# names that the documentation cites, but no code of this repository: of Java, Ignite, Kubernetes, Serilog and .NET
FOREIGN = {"ClassCastException", "MemoryConfiguration", "NoClassDefFoundError", "OrderedReady", "RuntimeDefault",
           "SourceContext", "TrimEnd"}
# what stands before a dot without being a class here: namespaces, options, Ignite's system schema, this convention
NO_CLASS = {"Apache", "AspNetCore", "Cache", "Class", "SYS"}
# files that a repository may have, but need not
OPTIONAL = {".agents/approvers"}


def read(path):
    with open(path, encoding="utf-8") as file:
        return file.read()


def anchor(heading):
    """The anchor that GitHub gives a heading."""
    text = re.sub(r"\[([^\]]*)\]\([^)]*\)", r"\1", heading).lower()
    return re.sub(r"[^\w\- ]", "", text).replace(" ", "-")


def without_code_blocks(text):
    return re.sub(r"^```.*?^```", "", text, flags=re.S | re.M)


def cites_heading(cited, headings):
    """Whether every heading of a list exists; a heading may hold a comma itself, and a number may follow it."""
    def exists(part):
        return any(heading.startswith(re.sub(r", \d+$", "", part)) for heading in headings)

    return exists(cited) or all(exists(part) for part in re.split(r"; |, (?=[A-Z])", cited))


def main():
    root = subprocess.run(["git", "rev-parse", "--show-toplevel"], capture_output=True, text=True, check=True)
    os.chdir(root.stdout.strip())
    listed = subprocess.run(["git", "ls-files", "-z", "--cached", "--others", "--exclude-standard"],
                            capture_output=True, text=True, check=True).stdout.split("\0")
    files = sorted(path for path in listed if os.path.isfile(path))
    pages = {path: without_code_blocks(read(path)) for path in files if path.endswith(".md")}
    headings = {path: re.findall(r"^#+ +(.*?) *$", text, flags=re.M) for path, text in pages.items()}
    # the files of a class: Class.cs and its parts, Class.Part.cs
    classes = {}
    for path in files:
        if path.endswith(".cs"):
            name = os.path.basename(path).split(".")[0]
            classes[name] = classes.get(name, "") + read(path)
    tests = " ".join(read(path) for path in files if path.startswith("tests/") and path.endswith(".cs"))

    code = "\n".join(path if path.endswith(".md") else path + open(path, encoding="utf-8", errors="ignore").read()
                     for path in files if not path.startswith((".agents/", "docs/tlaplus/")))
    names = set(re.findall(r"\w+", code)) | FOREIGN

    errors = []
    for path, text in pages.items():
        if path.startswith(RECORDS):
            continue
        # the page of the TLA+ spec names the spec's own actions, too
        for cited in re.findall(r"`([\w.]+)(?:\([^`]*\))?`", "" if path.startswith("docs/tlaplus/") else text):
            for name in re.findall(r"\b[A-Z][a-z0-9]+[A-Z]\w*", cited):
                if name not in names and "_" not in name:
                    errors.append((path, f"`{cited}`: no code names {name}"))
        for name, member in re.findall(r"`([A-Z]\w+)\.([A-Z]\w+)(?:\([^`]*\))?`", text):
            if name not in classes and name not in NO_CLASS:
                errors.append((path, f"`{name}.{member}`: no file has the class {name}"))
        for name, member in re.findall(r"`([A-Z]\w+)\.(\w+)(?:\([^`]*\))?`", text):
            if name in classes and member != "cs" and not re.search(rf"\b{member}\b", classes[name]):
                errors.append((path, f"`{name}.{member}`: {name} has no such member"))
        for test in re.findall(r"`(?:\w+\.)?([A-Z][a-z]\w*_\w+)`", text):
            if not re.search(rf"\b{test}\b", tests):
                errors.append((path, f"`{test}`: no test has that name"))
        for cited in re.findall(r"`((?:src|scripts|docs|tests|\.github|\.agents)/[\w./-]+)`", text):
            if "/bin/" not in cited and cited not in OPTIONAL and not os.path.exists(cited):
                errors.append((path, f"`{cited}`: no such file"))
        for link in re.findall(r"\]\(([^)\s]+)\)", text):
            if re.match(r"[a-z]+:", link):
                continue
            file, _, fragment = link.partition("#")
            target = os.path.normpath(os.path.join(os.path.dirname(path), file)) if file else path
            if not os.path.exists(target):
                errors.append((path, f"{link}: no such file"))
            elif fragment and target in headings and fragment not in map(anchor, headings[target]):
                errors.append((path, f"{link}: no such heading"))
        line = " ".join(text.split())
        cited_headings = re.findall(r"[(;] ?([A-Z][^()`;]+?) in `(docs/[\w/-]+\.md)`", line)
        cited_headings += [(cited, page) for page, cited in
                           re.findall(r"`(docs/[\w/-]+\.md)` \((?!Tier |Accepted)([A-Z](?:[^()]|\([^()]*\))*)\)", line)]
        for cited, page in cited_headings:
            if page in headings and not cites_heading(cited, headings[page]):
                errors.append((path, f"{cited} in `{page}`: no such heading"))

    for path, message in errors:
        print(f"::error file={path}::{message}")
    return 1 if errors else 0


if __name__ == "__main__":
    sys.exit(main())
