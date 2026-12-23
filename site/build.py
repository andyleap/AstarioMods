"""Build the player-facing web page into _site/ from INSTALL.md and each mod's README.

    pip install -r site/requirements.txt
    python site/build.py

Every src/<Name>/README.md gets its own page. A README's "# For mod developers" heading and what follows it are left
out. Links between pages are rewritten, other repository files link to GitHub, and a broken link fails the build.
Images (`![alt](images/x.png)`, next to the README) are copied to _site/img/, and a missing one fails the build.
"""
import html
import os
import posixpath
import re
import shutil
import sys
from pathlib import Path
from string import Template

from markdown_it import MarkdownIt

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "_site"
REPO = os.environ.get("GITHUB_REPOSITORY", "andyleap/AstarioMods")
BLOB = f"https://github.com/{REPO}/blob/main/"
DOWNLOAD = f"https://github.com/{REPO}/releases/latest/download/AstarioMods.zip"
DEV_HEADING = "\n# For mod developers"


def slug(text):
    """Heading anchors the way GitHub makes them."""
    return re.sub(r"[^\w\- ]", "", text.strip().lower()).replace(" ", "-")


def pages():
    """Repository path of each source file -> (output file, menu label or None for the title)."""
    found = {"INSTALL.md": ("index.html", "Install")}
    mods = sorted((ROOT / "src").glob("*/README.md"), key=lambda p: (p.parent.name == "Common", p.parent.name))
    for readme in mods:
        name = re.sub(r"(?<=[a-z0-9])(?=[A-Z])", "-", readme.parent.name).lower()
        found[readme.relative_to(ROOT).as_posix()] = (f"{name}.html", None)
    return found


def main():
    md = MarkdownIt("commonmark", {"html": False}).enable("table")
    sources = pages()
    docs, errors = {}, []

    for path, (out, label) in sources.items():
        text = (ROOT / path).read_text(encoding="utf-8").split(DEV_HEADING)[0]
        tokens = md.parse(text)
        title, anchors = None, set()
        for i, token in enumerate(tokens):
            if token.type == "heading_open":
                heading = "".join(c.content for c in tokens[i + 1].children if c.type in ("text", "code_inline"))
                title = title or heading
                anchor, n = slug(heading), 1
                while anchor in anchors:
                    anchor, n = f"{slug(heading)}-{n}", n + 1
                anchors.add(anchor)
                token.attrSet("id", anchor)
        docs[path] = dict(out=out, label=label or title, title=title, tokens=tokens, anchors=anchors)

    def rewrite(source, href):
        if re.match(r"[a-z]+:", href):
            return href
        path, _, anchor = href.partition("#")
        target = posixpath.normpath(posixpath.join(posixpath.dirname(source), path)) if path else source
        suffix = f"#{anchor}" if anchor else ""
        if target in docs:
            if not anchor or anchor in docs[target]["anchors"]:
                return (docs[target]["out"] if path else "") + suffix
            if DEV_HEADING in (ROOT / target).read_text(encoding="utf-8"):
                return BLOB + target + suffix  # a section left out of the page
        elif (ROOT / target).exists():
            return BLOB + target + suffix
        errors.append(f"{source}: broken link {href}")
        return href

    images = {}  # repository path -> file name under _site/img

    def image(source, src):
        if re.match(r"[a-z]+:", src):
            return src
        target = posixpath.normpath(posixpath.join(posixpath.dirname(source), src))
        if not (ROOT / target).is_file():
            errors.append(f"{source}: missing image {src}")
            return src
        images[target] = target.replace("src/", "", 1).replace("/", "-")
        return "img/" + images[target]

    for path, doc in docs.items():
        for token in doc["tokens"]:
            for child in token.children or []:
                if child.type == "link_open":
                    child.attrSet("href", rewrite(path, child.attrGet("href")))
                elif child.type == "image":
                    child.attrSet("src", image(path, child.attrGet("src")))

    template = Template((ROOT / "site" / "template.html").read_text(encoding="utf-8"))
    shutil.rmtree(OUT, ignore_errors=True)
    OUT.mkdir()
    for path, doc in docs.items():
        body = md.renderer.render(doc["tokens"], md.options, {})
        if doc["out"] == "index.html":
            button = f'<p><a class="button" href="{DOWNLOAD}">Download the mods</a></p>'
            body = body.replace("</h1>", "</h1>\n" + button, 1)
        current = ' aria-current="page"'
        nav = "".join(
            f'<a href="{d["out"]}"{current if d is doc else ""}>{html.escape(d["label"])}</a>' for d in docs.values()
        ) + f'<a href="https://github.com/{REPO}">GitHub</a>'
        page = template.substitute(title=html.escape(doc["title"]), nav=nav, body=body, source=BLOB + path)
        (OUT / doc["out"]).write_text(page, encoding="utf-8")
        print(f"{path} -> _site/{doc['out']}")

    if images:
        (OUT / "img").mkdir()
        for repo_path, name in images.items():
            shutil.copy(ROOT / repo_path, OUT / "img" / name)

    if errors:
        sys.exit("\n".join(errors))


if __name__ == "__main__":
    main()
