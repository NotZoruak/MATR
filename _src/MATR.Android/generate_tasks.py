"""按公共入口的选项顺序生成安卓任务，只写入构建目录。"""

import json
import re
import sys
from pathlib import Path


# 公共入口、安卓次数选项、尚未支持的选项、安卓专用替换。
RULES = {
    "daily-task": ("DailyTask", None, set(), {"DT_同步后勤": "安卓日课同步远征"}),
    "disassemble": ("Disassemble", None, set(), {}),
    "new-mix": ("NewMix", None, set(), {}),
    "flower-brush": ("FlowerBrush", "安卓刷花次数", {"FB_选择阵形"}, {}),
    "sortie": ("Sortie", "安卓常驻作战次数", set(),
               {"S_同步远征": "安卓作战同步远征"}),
    "activity": ("Activity", "安卓活动次数", set(),
                 {"选择活动": "安卓选择活动"}),
    # 安卓首版只扫描仓库，保留公共的触发间隔选项。
    "update-data": ("UpdateData", None, {"识别内容"}, {}),
}


def unique(items, key, value):
    matches = [item for item in items if item[key] == value]
    if len(matches) != 1:
        raise ValueError(f"{key}={value} 应唯一，实际匹配 {len(matches)} 项")
    return matches[0]


def project(common, name, fragment):
    options = common["option"]
    if name == "global-settings":
        local = fragment["option"]
        for key in ("客户端类型", "检测到顶号后结束任务"):
            default = options[key]["default_case"]
            unique(local[key]["cases"], "name", default)
            local[key]["default_case"] = default
        key = "其它客户端包名"
        source = unique(options[key]["inputs"], "name", "package_name")
        unique(local[key]["inputs"], "name", "package_name")["default"] = source["default"]
        section = unique(fragment["setting"], "name", "matr_expedition_settings")
        # 刷新间隔已在安卓远征开关下展示。
        roots = unique(common["task"], "entry", "Expedition")["option"]
        section["option"] = [key for key in roots if key != "RefreshInterval"]
        if roots.count("RefreshInterval") != 1 or not section["option"]:
            raise ValueError("后勤选项缺少刷新间隔或业务设置")
    if name not in RULES:
        return
    entry, repeat, excluded, aliases = RULES[name]
    task, = fragment["task"]
    if "option" in task:
        raise ValueError(f"{name} 不应重复声明公共选项列表")
    roots = unique(common["task"], "entry", entry)["option"]
    missing = (excluded | aliases.keys()) - set(roots)
    if missing or len(roots) != len(set(roots)):
        raise ValueError(f"{entry} 选项重复或差异规则失效：{missing}")
    keys = [repeat] if repeat else []
    for key in roots:
        if key not in options:
            raise ValueError(f"{entry} 引用未定义选项：{key}")
        if key not in excluded:
            keys.append(aliases.get(key, key))
    if len(keys) != len(set(keys)):
        raise ValueError(f"{entry} 安卓选项重复")
    for key in keys:
        if key in aliases.values() or key == repeat:
            if key not in fragment["option"]:
                raise ValueError(f"{entry} 缺少安卓选项：{key}")
        elif key in fragment["option"] and not (name == "update-data" and key == "触发间隔"):
            raise ValueError(f"{entry} 安卓片段重复定义公共选项：{key}")
    task["option"] = keys


def validate(output):
    definitions = set()
    owners = []
    tasks = set()
    for path in output.glob("*.json"):
        part = json.loads(path.read_bytes())
        options = part.get("option", {})
        duplicates = definitions.intersection(options)
        if duplicates:
            raise ValueError(f"{path.name} 重复定义选项：{duplicates}")
        definitions.update(options)
        for task in part.get("task", []):
            if task["name"] in tasks:
                raise ValueError(f"重复任务：{task['name']}")
            tasks.add(task["name"])
            owners.append(task)
        owners.extend(part.get("setting", []))
        for option in options.values():
            owners.extend(option.get("cases", []))
    for owner in owners:
        keys = owner.get("option", [])
        missing = set(keys) - definitions
        if missing or len(keys) != len(set(keys)):
            raise ValueError(f"{owner.get('name')} 选项重复或未定义：{missing}")


def formation_catalog(assets):
    """提取桌面编辑器的候选项、识别词和运行参数，定义变化时停止构建。"""
    desktop = assets.parent / "_src/MFAAvalonia"
    editor = (desktop / "ViewModels/UsersControls/FormationEditorViewModel.cs").read_text(encoding="utf8")
    processor = (desktop / "Extensions/MaaFW/MaaProcessor.cs").read_text(encoding="utf8")
    catalog = json.loads((assets / "resource/base/SwordBookCatalog.json").read_bytes())
    result = {"sword": list(dict.fromkeys(item["name"] for item in catalog if item.get("name")))}
    for key in ("Horse", "Equip", "Treasure"):
        values = json.loads(editor.split(f"{key}Options = ", 1)[1].split(";", 1)[0])
        if key == "Horse":
            result["horse"] = values
            continue
        field = "EquipNameMap" if key == "Equip" else "TreasureOcrNameMap"
        block = editor.split(field + " =", 1)[1].split("};", 1)[0]
        mapping = dict(re.findall(r'\["([^"]+)"\] = "([^"]+)"', block))
        result[key.lower()] = {v: "" if v == "无" else mapping[v] for v in values}
    for key in ("TeamClickCoords", "EquipTeamClickCoords", "TeamVerifyRois", "RecordSlotClickCoords"):
        raw = processor.split(f"Formation{key} =", 1)[1].split(";", 1)[0]
        rows = json.loads(re.sub(r",\s*]", "]", raw))
        if len(rows) != 5 or any(len(row) != (2 if key == "TeamClickCoords" else 4) for row in rows):
            raise ValueError(f"编队参数无效：{key}")
        result[key] = rows
    return result


def generate(assets, output):
    android = assets / "resource/android"
    if output.resolve() == (android / "tasks").resolve():
        raise ValueError("禁止将生成结果写回安卓源文件")
    common = json.loads((assets / "interface.json").read_bytes())
    imports = json.loads((android / "interface.json").read_bytes())["import"]
    seen = set()
    for path in imports:
        name = Path(path).stem
        if path != f"tasks/{name}.json" or name in seen:
            raise ValueError(f"安卓任务导入路径无效或重复：{path}")
        seen.add(name)
        fragment = json.loads((android / path).read_bytes())
        project(common, name, fragment)
        if name == "formation":
            source = unique(common["task"], "entry", "FormationConfig")
            if source["option"] != fragment["task"][0]["option"]:
                raise ValueError("桌面编队预设选项发生变化")
            fragment["option"]["FC_选择预设"] = {
                "label": common["option"]["FC_选择预设"]["label"], "type": "input",
                "inputs": [
                    {"name": "presets", "default": "[]", "pipeline_type": "string"},
                    {"name": "catalog", "default": json.dumps(formation_catalog(assets), ensure_ascii=False),
                     "pipeline_type": "string"},
                ],
            }
        (output / Path(path).name).write_text(
            json.dumps(fragment, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__" and sys.argv[1] == "--validate":
    validate(Path(sys.argv[2]))
elif __name__ == "__main__":
    generate(Path(sys.argv[1]), Path(sys.argv[2]))
