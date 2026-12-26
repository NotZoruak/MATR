"""用发布 tag 生成桌面包的资源接口，保留仓库中的开发版本。"""

import argparse
import json
import re
import sys
from pathlib import Path

from compress_json import fmt

if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8")

ROOT = Path(__file__).resolve().parents[1]
NUMBER = r"(?:0|[1-9][0-9]*)"
TAG = re.compile(rf"v{NUMBER}\.{NUMBER}\.{NUMBER}(?:-beta\.{NUMBER})?")


def render_interface(source: bytes, tag: str) -> bytes:
    if not TAG.fullmatch(tag):
        raise ValueError(f"版本 tag 格式错误 {tag}")
    config = json.loads(source)
    if not isinstance(config.get("version"), str):
        raise ValueError("资源接口缺少字符串字段 version")
    title = config.get("custom_title")
    if not isinstance(title, str):
        raise ValueError("资源接口缺少字符串字段 custom_title")
    # 标题可能单独滞后，不依赖它和源码 version 原本一致。
    match = re.fullmatch(rf"MATR {TAG.pattern}(?P<suffix>(?:\s.*)?)", title)
    if not match:
        raise ValueError("无法识别窗口标题中的 MATR 版本号")
    config["version"] = tag
    config["custom_title"] = f"MATR {tag}{match['suffix']}"
    result = (fmt(config) + "\n").encode("utf-8")
    if json.loads(result) != config:
        raise ValueError("生成的资源接口与预期配置不一致")
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("tag")
    parser.add_argument("output", type=Path, help="打包暂存目录内的 interface.json")
    args = parser.parse_args()
    target = args.output.resolve()
    if not target.is_relative_to(ROOT / "temp/pack") or target.name != "interface.json":
        parser.error("只允许在打包暂存目录生成 interface.json")
    data = render_interface((ROOT / "assets/interface.json").read_bytes(), args.tag)
    target.write_bytes(data)
    print(f"已写入资源版本和窗口标题 {args.tag}")


if __name__ == "__main__":
    main()
