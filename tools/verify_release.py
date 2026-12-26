"""校验桌面发布 tag、压缩包及目标平台的启动入口。"""

import argparse
import hashlib
import json
import os
import plistlib
import re
import subprocess
import sys
import tempfile
from pathlib import Path
from zipfile import ZipFile

from release_version import ROOT, TAG, render_interface

MAC_ROOT = "MATR.app/Contents/MacOS/"
CORE = "runtimes/libs/MFAAvalonia.Core.dll"
EXCLUDED = (
    "config/", "logs/", "debug/", "backup/", "temp/", "assets/config/",
    "assets/resource/android/", "assets/resource/config/", "assets/resource/temp/",
    "assets/resource/backup/", "assets/resource/base/image/unused/",
)
ANNOUNCEMENT = re.compile(r"assets/resource/announcement/[0-9]+-v.+ 更新公告\.md")


def require(condition, message):
    if not condition:
        raise ValueError(message)


def verify_interface(data, tag):
    config = json.loads(data)
    require(config["version"] == tag, f"资源版本 {config['version']} 与 {tag} 不一致")
    require(config["custom_title"].split()[:2] == ["MATR", tag], f"窗口标题与 {tag} 不一致")


def verify_layout(archive, prefix, tag):
    files = set()
    for entry in archive.infolist():
        name = entry.filename
        require(not name.startswith("/") and ".." not in name.split("/")
                and "\\" not in name and ":" not in name, f"无效压缩路径 {name}")
        if not name.startswith(prefix):
            require(name.startswith("MATR.app/"), f"发现应用包外的文件 {name}")
            continue
        path = name[len(prefix):]
        require(not path.lower().startswith(EXCLUDED) and not path.lower().endswith(".pdb")
                and not ANNOUNCEMENT.fullmatch(path), f"不应分发 {path}")
        if not entry.is_dir():
            require(path not in files, f"重复文件 {path}")
            files.add(path)

    required = {
        "MATR.dll", "libloader.dll", CORE, "assets/resource/base/pipeline/Sortie.json",
        "assets/resource/base/model/ocr/det.onnx", "assets/resource/base/model/ocr/rec.onnx",
        "assets/resource/base/model/ocr/keys.txt",
    }
    for note in (ROOT / "assets/resource/announcement").glob("*.md"):
        path = note.relative_to(ROOT).as_posix()
        if not ANNOUNCEMENT.fullmatch(path):
            required.add(path)
    require(not required - files, f"缺少文件 {sorted(required - files)}")
    require("MFAAvalonia.Core.dll" not in files, "核心程序集不能放在安装根目录")
    # 客户端会优先加载 interface.jsonc，禁止它遮蔽实际核对的接口。
    require(not any(path.lower() == "assets/interface.jsonc" for path in files),
            "发布包不应包含覆盖资源版本的 interface.jsonc")
    verify_interface(archive.read(prefix + "assets/interface.json"), tag)
    deps = json.loads(archive.read(prefix + "MATR.deps.json"))
    paths = {item.get("localPath") for target in deps["targets"].values()
             for lib in target.values() for name, item in lib.get("runtime", {}).items()
             if name == "MFAAvalonia.Core.dll"}
    require(paths == {CORE}, f"核心程序集路径错误 {paths}")
    config = json.loads(archive.read(prefix + "MATR.runtimeconfig.json"))
    props = config["runtimeOptions"]["configProperties"]
    for key in ("NetBeautyLibsDir", "SubdirectoriesToProbe"):
        require(props.get(key) == "runtimes/libs", f"运行库搜索路径错误 {key}")
    require(props.get("STARTUP_HOOKS") == "libloader", "启动加载器配置错误")


def verify_windows(archive):
    exe = archive.read("MATR.exe")
    pe = int.from_bytes(exe[60:64], "little")
    require(exe[pe:pe+6] == b"PE\0\0\x64\x86" and exe[pe+92:pe+94] == b"\x02\x00",
            "MATR.exe 必须是 Windows x64 图形界面程序")
    native = "runtimes/win-x64/native/"
    archive.getinfo(native + "libSkiaSharp.dll")
    verify_maafw(archive, "win-x64", native)


def verify_maafw(archive, rid, native):
    """Windows 核对本次生成的补丁，其余原生库按 NuGet 官方文件逐项校验。"""
    manifest = json.loads((ROOT / "tools/maafw-runtime.json").read_bytes())
    for name, expected in manifest[rid].items():
        content = archive.read(native + name)
        if rid == "win-x64" and name == "MaaFramework.dll":
            expected = os.environ.get("MATR_PATCH_SHA256")
            if not expected:
                receipt = ROOT / "runtimes/patches/win-x64/native/cpu-nospin.json"
                expected = json.loads(receipt.read_bytes())["sha256"]
            expected = expected.lower()
            for marker in (f"v{manifest['version']}+cpu-nospin", "session.intra_op.allow_spinning",
                           "session.inter_op.allow_spinning", "MATR_OCR_THREADS"):
                require(marker.encode() in content, f"缺少 CPU OCR 补丁标记 {marker}")
        digest = hashlib.sha256(content).hexdigest()
        require(digest == expected, f"MaaFramework {manifest['version']} 运行库摘要不一致 {name}")


def verify_macos(archive, tag):
    verify_maafw(archive, "osx-arm64", MAC_ROOT + "runtimes/osx-arm64/native/")
    info = plistlib.loads(archive.read("MATR.app/Contents/Info.plist"))
    require(info["CFBundleExecutable"] == "MATR", "应用入口错误")
    for key in ("CFBundleVersion", "CFBundleShortVersionString"):
        require(info[key] == tag[1:].split("-")[0], f"应用版本错误 {key}")
    entry = archive.getinfo(MAC_ROOT + "MATR")
    require(entry.create_system == 3 and entry.external_attr >> 16 & 0o100,
            "macOS 入口缺少 Unix 执行权限")
    with archive.open(entry) as exe:
        require(exe.read(8) == bytes.fromhex("cffaedfe0c000001"), "入口不是 ARM64 Mach-O")
    for path in ("libhostfxr.dylib", "runtimes/libs/libSkiaSharp.dylib",
                 "runtimes/osx-arm64/native/libMaaFramework.dylib",
                 "runtimes/osx-arm64/native/libMaaUtils.dylib"):
        archive.getinfo(MAC_ROOT + path)


def smoke_test(archive, mac):
    require(sys.platform == ("darwin" if mac else "win32"), "请在对应目标平台验证启动")
    with tempfile.TemporaryDirectory() as directory:
        if mac:
            # 用系统工具解压，不能在测试时补写权限掩盖打包错误。
            subprocess.run(["ditto", "-x", "-k", archive.filename, directory], check=True)
            exe = Path(directory) / MAC_ROOT / "MATR"
            require(os.access(exe, os.X_OK), "解压后的 MATR 不可执行")
        else:
            archive.extractall(directory)
            exe = Path(directory) / "MATR.exe"
        result = subprocess.run([exe, "--identify"], cwd=exe.parent, capture_output=True, timeout=30)
        require(result.returncode == 0 and result.stdout.strip() == b"MFAAvalonia",
                f"启动标识异常，退出码 {result.returncode}，输出 {result.stdout!r} {result.stderr!r}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("tag")
    parser.add_argument("--platform", choices=("win-x64", "macos-arm64"))
    parser.add_argument("--smoke", action="store_true")
    args = parser.parse_args()
    if args.smoke and not args.platform:
        parser.error("启动检查需要指定平台")
    require(TAG.fullmatch(args.tag), f"版本 tag 格式错误 {args.tag}")
    if not args.platform:
        # 构建前只预检能否生成目标版本，成品检查必须直接读取 ZIP 原文。
        verify_interface(render_interface((ROOT / "assets/interface.json").read_bytes(), args.tag), args.tag)
    else:
        mac = args.platform == "macos-arm64"
        with ZipFile(ROOT / "dist" / f"MATR-{args.tag}-{args.platform}.zip") as archive:
            corrupt = archive.testzip()
            require(corrupt is None, f"压缩文件损坏 {corrupt}")
            verify_layout(archive, MAC_ROOT if mac else "", args.tag)
            if mac:
                verify_macos(archive, args.tag)
            else:
                verify_windows(archive)
            if args.smoke:
                smoke_test(archive, mac)
    print(f"{args.tag} {args.platform or '资源接口生成预检'} 校验通过")


if __name__ == "__main__":
    main()
