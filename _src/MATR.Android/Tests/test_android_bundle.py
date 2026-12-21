"""检查 APK 内最终生效的任务、名单与后勤配置，不连接游戏。"""
import io
import json
from pathlib import Path
import sys
from zipfile import ZipFile

from PIL import Image

ROOT = Path(__file__).resolve().parents[3]


def verify(apk):
    with ZipFile(apk) as package:
        assert "lib/arm64-v8a/libmatr-android.so" in package.namelist()
        files = package.namelist()
        branding = ROOT / "assets/resource/android/branding"
        assert not any("/ic_profile_launcher." in name or "/ic_profile_splash." in name for name in files)
        for name in ("ic_launcher", "ic_launcher_round"):
            adaptive, = [path for path in files if path.startswith("res/mipmap-anydpi")
                         and path.endswith(f"/{name}.xml")]
            xml = package.read(adaptive)
            for tag in ("adaptive-icon", "background", "foreground"):
                assert any(tag.encode(codec) in xml for codec in ("utf-8", "utf-16le"))
        for density, size in zip(("mdpi", "hdpi", "xhdpi", "xxhdpi", "xxxhdpi"), (48, 72, 96, 144, 192)):
            folder = f"mipmap-{density}"
            for suffix in ("", "_round", "_foreground"):
                filename = f"ic_launcher{suffix}.webp"
                path, = [item for item in files if item.startswith(f"res/{folder}")
                         and item.endswith("/" + filename)]
                data = package.read(path)
                assert data == (branding / folder / filename).read_bytes(), path
                with Image.open(io.BytesIO(data)) as image:
                    side = size * 108 // 48 if suffix == "_foreground" else size
                    assert image.size == (side, side)
                    if suffix == "_foreground":
                        left, top, right, bottom = image.getchannel("A").getbbox()
                        assert abs((bottom - top) / side - 229 / 432) < 0.02
                        assert abs((right - left) / (bottom - top) - 365 / 430) < 0.03
                    else:
                        assert image.convert("RGB").getpixel((side // 2, side // 5)) == (255, 255, 255)
        for resource in ("ic_notification", "ic_progress_tracker"):
            vector = package.read(f"res/drawable/{resource}.xml")
            for attr in ("vector", "viewportWidth", "viewportHeight", "pathData"):
                assert any(attr.encode(codec) in vector for codec in ("utf-8", "utf-16le"))
        with ZipFile(io.BytesIO(package.read("assets/pi.zip"))) as bundle:
            interface = json.loads(bundle.read("interface.json"))
            fragments = [json.loads(bundle.read(path)) for path in interface["import"]]
            catalog = json.loads(bundle.read("resource/base/SwordBookCatalog.json"))
            defaults = json.loads(bundle.read("resource/base/SwordAllowListDefaults.json"))
            hyakki = json.loads(bundle.read("resource/base/pipeline/Hyakki.json"))
            original_hyakki = json.loads((ROOT / "assets/resource/base/pipeline/Hyakki.json").read_bytes())
            assert "post_wait_freezes" not in hyakki["HK_IsPreSortieConfirm"]
            for name in ("HK_IsPreSortieConfirm", "HK_PostSortieHub", "HK_SortieSuccess"):
                assert hyakki[name]["next"] == original_hyakki[name]["next"]
            flower = json.loads(bundle.read("resource/base/pipeline/FlowerBrush.json"))
            interruption = json.loads(bundle.read("resource/base/pipeline/Interruption.json"))
            assert interruption["IsGameIcon"]["enabled"] is False
            assert interruption["IsGameIcon"]["recognition"]["type"] == "TemplateMatch"
            expedition = json.loads(bundle.read("resource/base/pipeline/Expedition.json"))
            complete = expedition["E_LogDispatch"]
            assert complete["action"]["custom_action"] == "ExpeditionBatchAction"
            assert complete["action"]["custom_action_param"]["stage"] == "complete"
            assert complete.get("post_delay", 100) < 2000
            assert expedition["E_BatchConfirmDispatch"]["next"] == ["E_BatchSelectTeam"]
            round_logs = set()
            for source in (ROOT / "assets/resource/base/pipeline").glob("*.json"):
                if "完成一圈" not in source.read_text(encoding="utf8"):
                    continue
                android = json.loads(bundle.read("resource/base/pipeline/" + source.name))
                for name, node in json.loads(source.read_bytes()).items():
                    for event, message in node.get("focus", {}).items():
                        if isinstance(message, dict) and "完成一圈" in message.get("content", ""):
                            action = android[name]["action"]
                            assert action["custom_action"] == "MatrReportRound"
                            counter = "MatrAndroidSortieRunRound" if name.startswith("S_") else "MatrAndroidActivityRound"
                            assert action["custom_action_param"] == {"counter": counter, "message": message["content"]}
                            assert event not in android[name].get("focus", {})
                            round_logs.add(name)
            assert {"S_CompleteRound", "HK_TerminateRound"} <= round_logs
            for path in bundle.namelist():
                if path.startswith("resource/base/pipeline/") and path.endswith(".json"):
                    for name, node in json.loads(bundle.read(path)).items():
                        focus = node.get("focus")
                        if isinstance(focus, dict):
                            for message in focus.values():
                                if isinstance(message, dict):
                                    channels = message.get("display", [])
                                    assert "file" not in channels, (path, name)
            assert "tasks/daily-task.json" not in bundle.namelist()

    tasks = [task for part in fragments for task in part.get("task", [])]
    assert [task["name"] for task in tasks] == [
        "唤醒本丸", "常驻作战", "活动综合", "刀解清仓", "习合搓糖", "刷花回气", "本丸后勤"
    ]
    assert not tasks[0].get("option") and not tasks[-1].get("option")
    options = {}
    for part in fragments:
        current = part.get("option", {})
        assert not options.keys() & current.keys()
        options.update(current)
    settings = fragments[0]
    sections = settings["setting"]
    assert [section["label"] for section in sections] == [
        "客户端类型", "刀解/合成许可名单", "无响应时自动重启", "检测到顶号后自动结束任务", "刀剑掉落播报", "后勤配置"
    ]
    assert settings["global_option"] == [key for section in sections for key in section["option"]]
    assert sections[-1]["option"] == ["远征", "修刀", "内番"]
    assert not {"联动本丸刀帐", "自动刷取内番服", "识别游戏图标"} & options.keys()
    for owner in tasks + sections + [case for opt in options.values() for case in opt.get("cases", [])]:
        assert not set(owner.get("option", [])) - options.keys(), owner.get("name")

    def yes(key):
        return next(case for case in options[key]["cases"] if case["name"] == "Yes")

    assert yes("内番")["option"] == ["自动使用堆肥", "耕作加成满值时跳过内番"]
    assert yes("修刀")["option"] == ["选择工坊", "筛选条件"]
    assert options["疲劳阈值"]["inputs"][0]["default"] == "91"
    assert options["RefreshInterval"]["inputs"][0]["default"] == "600"
    assert options["安卓作战同步远征"]["label"] == "同步后勤"
    assert options["D_OnlyAllowedSwords"]["default_case"] == "No"
    assert yes("D_OnlyAllowedSwords")["pipeline_override"]["D_ClickDisassembleSelectAll"]["enabled"] is False
    activity_task = tasks[2]
    assert activity_task["option"] == ["安卓活动次数", "安卓选择活动"]
    assert activity_task["entry"] == "MatrAndroidActivityEntry"
    times = options["安卓活动次数"]
    assert times["label"] == "重复次数"
    field, = times["inputs"]
    assert field["default"] == "1" and field["pipeline_type"] == "int"
    for name in ("MatrAndroidActivityRound", "TT_CheckTargetSword", "TT_CheckNonTargetSword"):
        assert times["pipeline_override"][name] == {"max_hit": "{" + field["name"] + "}"}
    routes = activity_task["pipeline_override"]
    assert "RB_HalfRoundDone" not in routes
    assert len([n for n in routes.values() if n.get("next") == [activity_task["entry"]]]) == 10
    assert len(options["安卓选择活动"]["cases"]) == 7
    assert flower["FB_IsSwordSelect"]["action"]["custom_action"] == "FlowerBrushSwordSelectionAction"
    assert options["安卓刷花次数"]["inputs"][0]["default"] == "1"
    desktop = json.loads((ROOT / "assets/interface.json").read_bytes())
    assert interface["version"] == desktop["version"]
    selection = options["安卓选择活动"]
    assert selection["label"] == "选择活动"
    expected = [case.get("label", case["name"]) for case in desktop["option"]["选择活动"]["cases"]
                if case["name"] != "当前活动"]
    assert [case["label"] for case in selection["cases"]] == expected
    for activity in selection["cases"]:
        sync, = [key for key in activity["option"] if options[key].get("label") == "同步后勤"]
        patch = yes(sync)["pipeline_override"]
        assert any(v.get("next") == ["MatrAndroidBattleExpeditionStart"] for v in patch.values())
        assert patch["E_TimerStart"]["next"] == ["MatrAndroidBattleCloseExpedition"]
        assert patch["MatrAndroidBattleCloseExpedition"]["next"][0].endswith("_NavigateToActivity")
    for team in "一二三四五":
        definition = options["部队" + team]
        assert definition["default_case"] == "休息"
        assert next(c for c in definition["cases"] if c["name"] == "休息")["label"] == "休息"
    for index, entry in [(3, "Disassemble"), (4, "NewMix"), (5, "FlowerBrush")]:
        original = next(task for task in desktop["task"] if task["entry"] == entry)
        expected_options = original["option"].copy()
        if entry == "NewMix":
            # 安卓习合只提供刀种筛选，不使用桌面端的许可名单开关。
            expected_options.remove("NM_OnlyAllowedSwords")
        elif entry == "FlowerBrush":
            expected_options.remove("FB_选择阵形")
            expected_options.insert(0, "安卓刷花次数")
        assert tasks[index]["option"] == expected_options
    names = {s["name"] for s in catalog if not s.get("typeOnly")}
    for keys, prefix, selected in [
        (sections[1]["option"], "allow_sword", set(defaults)),
        (yes("刀剑掉落播报")["option"], "drop_sword", set()),
    ]:
        assert len(keys) == 8
        assert {name for key in keys for name in options[key]["default_case"]} == selected
        cases = [case for key in keys for case in options[key]["cases"]]
        assert {case["name"] for case in cases} == names
        for case in cases:
            attach = case["pipeline_override"]["MatrAndroidSettings"]["attach"]
            assert attach == {prefix + ":" + case["name"]: True}
    print(f"通过：{len(tasks)} 项任务，{len(options)} 个选项，{len(names)} 把刀剑，{len(defaults)} 个默认许可项。")


if __name__ == "__main__":
    verify(Path(sys.argv[1]))
