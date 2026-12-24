"""按发布频道选择提交范围，生成本地公告预览或查询起始版本。"""

import argparse
import os
import subprocess
import sys
from datetime import datetime, timedelta, timezone
from pathlib import Path

from release_version import TAG

ROOT = Path(__file__).resolve().parents[1]


def run(*args):
    return subprocess.check_output(args, cwd=ROOT, encoding="utf-8").strip()


def version_key(tag):
    version, _, beta = tag[1:].partition("-beta.")
    # 同一版本的正式版排在所有测试版之后，测试序号按数字比较。
    return (*map(int, version.split(".")), not beta, int(beta or 0))


def previous_tag(tag, tags):
    current = version_key(tag)
    candidates = (
        name for name in tags
        if TAG.fullmatch(name) and version_key(name) < current
        and ("-beta." in tag or "-beta." not in name)
    )
    return max(candidates, key=version_key, default=None)


def previous_tag_for(tag):
    """从本地 tag 历史中找到当前版本应使用的公告起点。"""
    target = run("git", "rev-parse", "--verify", f"refs/tags/{tag}^{{commit}}")
    tags = run("git", "tag", "--merged", target).splitlines()
    return previous_tag(tag, tags)


def generate(tag, preview_from=None):
    if preview_from:
        base, target = preview_from, "HEAD"
        if previous_tag(tag, [base]) != base:
            raise ValueError("预览起点必须是符合当前频道规则的更早版本")
    else:
        target = run("git", "rev-parse", "--verify", f"refs/tags/{tag}^{{commit}}")
        base = previous_tag_for(tag)
        if not base:
            raise ValueError("找不到上一版本，请检查是否已获取完整历史和 tag")

    print(f"公告范围 {base}..{target}", file=sys.stderr)
    args = ["git-cliff", "--no-exec", "--config", ".github/cliff.toml"]
    if os.environ.get("GITHUB_TOKEN") and not preview_from:
        args.extend(["--github-repo", "NotZoruak/MATR"])
    else:
        args.append("--offline")
    body = run(*args, f"refs/tags/{base}..{target}")
    if not body:
        print("未筛选出公告条目，发布前请人工核对本次变更。", file=sys.stderr)
    date = datetime.now(timezone(timedelta(hours=8))).date()
    return (
        f"## 【 {tag} 】 ({date})\n\n"
        f"{body or '本次没有自动提取到的更新条目，请在发布前补充说明。'}\n\n"
        f"**版本变更**：{base} → {tag}\n\n"
        "[已有 Mirror酱 CDK？前往 Mirror酱 高速下载]"
        "(https://mirrorchyan.com/zh/projects?rid=MATR&source=matr-announcement)\n"
    )


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("tag", help="目标版本 tag")
    parser.add_argument("--preview-from", help="从指定版本到本地 HEAD 离线预览，无需创建新 tag")
    parser.add_argument(
        "--previous-tag",
        action="store_true",
        help="只输出 GitHub 自动公告应使用的起始 tag",
    )
    parser.add_argument("--output", type=Path, help="公告 Markdown 输出路径")
    args = parser.parse_args()
    if not TAG.fullmatch(args.tag):
        parser.error("版本格式应为 vX.Y.Z 或 vX.Y.Z-beta.N")
    if args.previous_tag:
        base = previous_tag_for(args.tag)
        if not base:
            parser.error("找不到上一版本，请检查是否已获取完整历史和 tag")
        print(base)
        sys.exit(0)
    notes = generate(args.tag, args.preview_from)
    if args.output:
        args.output.write_text(notes, encoding="utf-8", newline="\n")
    else:
        print(notes, end="")
