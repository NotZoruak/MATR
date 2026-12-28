"""把 GitHub 自动生成的更新公告整理成应用内可直接显示的 Markdown。"""

import argparse
import re
from pathlib import Path


PULL_REQUEST = re.compile(
    r"^(?P<prefix>[-*+]\s+)(?P<title>.+?)\s+by\s+"
    r"(?P<author>@[\w-]+(?:\[bot\])?)\s+in\s+"
    r"(?P<url>https://github\.com/[\w.-]+/[\w.-]+/pull/(?P<number>\d+))\s*$"
)
WHAT_CHANGED = re.compile(r"^##\s+What['’]s Changed\s*$", re.IGNORECASE)
SECTION_TITLE = re.compile(r"^#{1,6}\s+(新增|修复|优化|依赖更新|新贡献者|New Contributors)\s*$")


def format_notes(body: str, version: str, previous_version: str, mirror_url: str) -> str:
    """删除 GitHub 默认标题并压缩作者、PR 信息。"""
    lines = []
    for line in body.replace("\r\n", "\n").split("\n"):
        if WHAT_CHANGED.fullmatch(line.strip()):
            continue

        line = SECTION_TITLE.sub(r"#### \1", line)
        match = PULL_REQUEST.fullmatch(line)
        if match:
            line = (
                f"{match['prefix']}{match['title']}（{match['author']} · "
                f"[#{match['number']}]({match['url']})）"
            )
        lines.append(line.rstrip())

    content = "\n".join(lines).strip()
    sections = [f"### {version}", f"**版本变更**：{previous_version} → {version}"]
    if content:
        sections.append(content)
    sections.append(f"[前往 Mirror酱 高速下载]({mirror_url})")
    return "\n\n".join(sections) + "\n"


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("input", type=Path)
    parser.add_argument("output", type=Path)
    parser.add_argument("--version", required=True)
    parser.add_argument("--previous-version", required=True)
    parser.add_argument("--mirror-url", required=True)
    args = parser.parse_args()
    args.output.write_text(
        format_notes(
            args.input.read_text(encoding="utf-8"),
            args.version,
            args.previous_version,
            args.mirror_url,
        ),
        encoding="utf-8",
        newline="\n",
    )


if __name__ == "__main__":
    main()
