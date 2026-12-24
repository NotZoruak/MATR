"""检查仓内宿主文件与上游基线、已登记定制是否一致。"""

import hashlib
import json
import os
import sys
from pathlib import Path

HERE = Path(__file__).resolve().parent


def verify(root, metadata=HERE):
    baseline = json.loads((metadata / "host-baseline.json").read_bytes())
    pinned = json.loads((metadata / "upstream.json").read_bytes())["commit"]
    marker = (root / ".matr-upstream-commit").read_text(encoding="utf-8").strip()
    if marker != pinned or baseline["commit"] != pinned:
        raise ValueError("宿主基线提交不匹配")
    expected = baseline["files"]
    for name, digest in json.loads((metadata / "host-changes.json").read_bytes()).items():
        if digest is None:
            del expected[name]
        else:
            expected[name] = digest

    actual = set()
    for directory, folders, files in os.walk(root):
        path = Path(directory)
        relative = path.relative_to(root).as_posix()
        if relative == ".":
            folders[:] = [d for d in folders if d not in {
                ".gradle", ".kotlin", ".idea", ".maa-cache", ".maafw", "build"
            }]
        elif relative in {"app", "build-logic", "build-logic/convention", "annotation-api", "hidden-api",
                          "ksp-processor", "macrobenchmark", "semi-icons", "testapp"}:
            folders[:] = [d for d in folders if d not in {"build", ".cxx", ".gradle", ".kotlin"}]
        elif relative == "app/src/main" and "jniLibs" in folders:
            folders.remove("jniLibs")
        for filename in files:
            name = (path / filename).relative_to(root).as_posix()
            if name not in {".matr-upstream-commit", "local.properties", ".maafwversion"}:
                actual.add(name)
    errors = [f"未登记或缺失 {name}" for name in sorted(actual ^ expected.keys())]
    for name in sorted(actual & expected.keys()):
        digest = hashlib.sha256((root / name).read_bytes()).hexdigest()
        if digest != expected[name]:
            errors.append(f"内容变化 {name} SHA256={digest}")
    if errors:
        raise ValueError("\n".join(errors))
    return len(actual)


if __name__ == "__main__":
    print(f"宿主校验通过，共 {verify(Path(sys.argv[1]).resolve())} 个文件")
