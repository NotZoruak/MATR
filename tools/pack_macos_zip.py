"""在 Windows 上生成带 Unix 权限的 macOS 应用压缩包。"""

import shutil
import sys
from pathlib import Path
from zipfile import ZIP_DEFLATED, ZipFile, ZipInfo


def pack(source: Path, destination: Path) -> None:
    with ZipFile(destination, "w") as archive:
        for path in sorted((source / "MATR.app").rglob("*")):
            entry = ZipInfo.from_file(path, path.relative_to(source).as_posix())
            # 只写权限位时，解压工具可能按 Windows 文件解释并丢掉执行权限。
            entry.create_system = 3
            if entry.is_dir():
                entry.external_attr = (0o40755 << 16) | 0x10
                archive.writestr(entry, b"")
                continue
            with path.open("rb") as data:
                executable = path.name in {"MATR", "createdump"} or data.read(2) == b"#!"
                data.seek(0)
                entry.external_attr = (0o100755 if executable else 0o100644) << 16
                entry.compress_type = ZIP_DEFLATED
                with archive.open(entry, "w") as output:
                    shutil.copyfileobj(data, output)


if __name__ == "__main__":
    pack(Path(sys.argv[1]), Path(sys.argv[2]))
