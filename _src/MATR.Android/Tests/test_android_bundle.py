"""检查 APK 内最终生效的任务、名单与后勤配置，不连接游戏。"""
import io
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
from zipfile import ZipFile

from PIL import Image

ROOT = Path(__file__).resolve().parents[3]


def find_aapt2():
    """在 Android SDK 或 PATH 中查找 aapt2，用于读取 release 包缩短后的资源名。"""
    for env_name in ("ANDROID_SDK_ROOT", "ANDROID_HOME"):
        sdk = os.environ.get(env_name)
        if not sdk:
            continue
        build_tools = Path(sdk) / "build-tools"
        if not build_tools.is_dir():
            continue
        for version in sorted(build_tools.iterdir(), reverse=True):
            for name in ("aapt2.exe", "aapt2"):
                candidate = version / name
                if candidate.is_file():
                    return str(candidate)
    return shutil.which("aapt2")


def read_resource_files(apk):
    """返回资源名到 (配置, 包内路径) 列表的映射；没有 aapt2 时返回 None。"""
    aapt2 = find_aapt2()
    if not aapt2:
        return None
    result = subprocess.run(
        [aapt2, "dump", "resources", str(apk)],
        capture_output=True,
        text=True,
        encoding="utf-8",
        errors="replace",
    )
    if result.returncode != 0:
        return None
    resources = {}
    current = None
    for line in result.stdout.splitlines():
        match = re.match(r"^\s*resource 0x[0-9a-f]+ (\S+)\s*$", line)
        if match:
            current = match.group(1).split(":")[-1]
            resources.setdefault(current, [])
            continue
        match = re.match(r"^\s*\(([^)]*)\) \(file\) (\S+)(?: type=\S+)?\s*$", line)
        if match and current is not None:
            resources[current].append((match.group(1), match.group(2)))
    return resources


def pick_resource(resources, name, config_prefix=None, exact_config=None):
    """按资源名与配置挑选包内路径，配置名如 mdpi、anydpi-v26 或空字符串。"""
    for config, path in resources[name]:
        if exact_config is not None and config != exact_config:
            continue
        if config_prefix is not None and not config.startswith(config_prefix):
            continue
        return path
    raise AssertionError(f"APK 缺少资源 {name}（配置 {config_prefix or exact_config}）")


def registered_agent_callbacks():
    names = set()
    pattern = re.compile(
        r'(?:MaaAgentServerRegisterCustomAction|LogisticsRegisterAction|LogisticsRegisterRecognition|'
        r'DailyRegisterAction|DailyRegisterRecognition|DragRegisterAction|DungeonRegisterAction)\(\s*(["\w]+)\s*,'
    )
    for path in (ROOT / "_src/MATR.Android/Agent").rglob("*.cs"):
        source = path.read_text(encoding="utf8")
        constants = dict(re.findall(r'const string (\w+)\s*=\s*"([^"]+)"', source))
        for value in pattern.findall(source):
            if value.startswith('"'):
                names.add(value[1:-1])
            elif value in constants:
                names.add(constants[value])
    return names


def assert_no_override(value, node_name, trail="接口"):
    if isinstance(value, dict):
        assert node_name not in value, f"{trail}仍覆盖 {node_name}"
        for key, child in value.items():
            assert_no_override(child, node_name, f"{trail}.{key}")
    elif isinstance(value, list):
        for index, child in enumerate(value):
            assert_no_override(child, node_name, f"{trail}[{index}]")


def verify(apk, expected_version=None):
    with ZipFile(apk) as package:
        assert "lib/arm64-v8a/libmatr-android.so" in package.namelist()
        files = package.namelist()
        resources = read_resource_files(apk)
        assert {
            name.split("/")[1] for name in files if name.startswith("lib/")
        } == {"arm64-v8a"}, "MATR APK 必须只包含 arm64-v8a 原生库"
        branding = ROOT / "assets/resource/android/branding"
        assert not any("/ic_profile_launcher." in name or "/ic_profile_splash." in name for name in files)
        assert any(
            b"run_focus_popup" in package.read(name)
            for name in files
            if name.endswith(".dex")
        )
        for name in ("ic_launcher", "ic_launcher_round"):
            if resources is not None:
                adaptive = pick_resource(resources, f"mipmap/{name}", config_prefix="anydpi")
            else:
                adaptive, = [path for path in files if path.startswith("res/mipmap-anydpi")
                             and path.endswith(f"/{name}.xml")]
            xml = package.read(adaptive)
            for tag in ("adaptive-icon", "background", "foreground"):
                assert any(tag.encode(codec) in xml for codec in ("utf-8", "utf-16le"))
        for density, size in zip(("mdpi", "hdpi", "xhdpi", "xxhdpi", "xxxhdpi"), (48, 72, 96, 144, 192)):
            folder = f"mipmap-{density}"
            for suffix in ("", "_round", "_foreground"):
                filename = f"ic_launcher{suffix}.webp"
                if resources is not None:
                    candidates = resources[f"mipmap/ic_launcher{suffix}"]
                    path, = [item for config, item in candidates if config.split("-")[0] == density]
                else:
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
            if resources is not None:
                vector = package.read(pick_resource(resources, f"drawable/{resource}", exact_config=""))
            else:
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
            equip_supply = json.loads(bundle.read("resource/base/pipeline/EquipSupply.json"))
            assert equip_supply["CheckAutoEquipShortage"]["next"] == [
                "EquipCraft", "StopOnAutoEquipShortage"
            ]
            equip_craft = json.loads(bundle.read("resource/base/pipeline/EquipCraft.json"))
            for node_name, mode in (
                ("EQC_CheckCraftLimit", "count"),
                ("EQC_CheckCraftResources", "resource"),
                ("EQC_CheckCraftInventoryLimit", "inventory"),
                ("EQC_CheckCraftSuccess", "success"),
            ):
                recognition = equip_craft[node_name]["recognition"]
                assert recognition["param"]["custom_recognition"] == "EquipCraftRecognition"
                assert recognition["param"]["custom_recognition_param"]["mode"] == mode
            hakusan = json.loads(bundle.read("resource/base/pipeline/TaskHakusanRepair.json"))
            original_hakusan = json.loads(
                (ROOT / "assets/resource/base/pipeline/TaskHakusanRepair.json").read_bytes()
            )
            assert hakusan["THR_IsSwordFiltered"] == original_hakusan["THR_IsSwordFiltered"]
            expedition = json.loads(bundle.read("resource/base/pipeline/Expedition.json"))
            complete = expedition["E_LogDispatch"]
            assert complete["action"]["custom_action"] == "ExpeditionBatchAction"
            assert complete["action"]["custom_action_param"]["stage"] == "complete"
            assert complete.get("post_delay", 100) < 2000
            assert expedition["E_ConfirmRepair"]["action"]["custom_action"] == "RepairStartLogAction"
            fallback_source = (ROOT / "_src/MATR.Android/Agent/FallbackCallbacks.cs").read_text(encoding="utf8")
            assert "MaaAgentServerRegisterCustomAction" not in fallback_source
            report_source = (ROOT / "_src/MATR.Android/Agent/NaibanReportCallbacks.cs").read_text(encoding="utf8")
            assert 'MaaAgentServerRegisterCustomAction("NaibanReportLogAction"' in report_source
            assert "context.ClickWithProgress(x, y)" in report_source
            repair_source_path = ROOT / "_src/MATR.Android/Agent/RepairStartLogCallbacks.cs"
            assert repair_source_path.exists(), "安卓端必须提供真实的修刀动作回调"
            repair_source = repair_source_path.read_text(encoding="utf8")
            assert 'MaaAgentServerRegisterCustomAction("RepairStartLogAction"' in repair_source
            assert "ReadRepairDetail" in repair_source
            assert "repairContext.ClickWithProgress" in repair_source
            assert expedition["E_BatchConfirmDispatch"]["next"] == ["E_BatchSelectTeam"]
            # 资源点必须在安装包中保留真实回调及原始识别区域，避免汇总永久为空。
            for source in (ROOT / "assets/resource/base/pipeline").glob("*.json"):
                if "ResourcePointLogAction" not in source.read_text(encoding="utf8"):
                    continue
                android = json.loads(bundle.read("resource/base/pipeline/" + source.name))
                for name, node in json.loads(source.read_bytes()).items():
                    original = node.get("action", {})
                    if not isinstance(original, dict) or original.get("custom_action") != "ResourcePointLogAction":
                        continue
                    action = android[name]["action"]
                    assert action.get("custom_action") == "ResourcePointLogAction", name
                    expected = original["custom_action_param"]
                    if isinstance(expected, str):
                        expected = json.loads(expected)
                    assert action["custom_action_param"] == expected, name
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
            file_events = 0
            for source in (ROOT / "assets/resource/base/pipeline").glob("*.json"):
                path = "resource/base/pipeline/" + source.name
                if path not in bundle.namelist():
                    continue
                packaged = json.loads(bundle.read(path))
                for name, node in json.loads(source.read_bytes()).items():
                    for event, message in node.get("focus", {}).items():
                        if not isinstance(message, dict) or "file" not in message.get("display", []):
                            continue
                        if name in round_logs and "完成一圈" in message.get("content", ""):
                            continue
                        assert packaged[name]["focus"][event] == message, (path, name, event)
                        file_events += 1
            assert file_events > 0
            assert {"tasks/daily-task.json", "tasks/formation.json"} <= set(bundle.namelist())

            original_interruption = json.loads(
                (ROOT / "assets/resource/base/pipeline/Interruption.json").read_bytes()
            )
            report_node = interruption["IsInternalReport"]
            assert report_node == original_interruption["IsInternalReport"]
            assert report_node["action"]["type"] == "Custom"
            assert report_node["action"]["custom_action"] == "NaibanReportLogAction"
            assert report_node["action"]["custom_action_param"]["click"] == [
                569, 322, 138, 31
            ]
            assert_no_override(fragments, "IsInternalReport")

            expedition_packaged = expedition
            assert expedition_packaged["E_BatchCheckConfiguredMembers"]["enabled"] is False, (
                "未实现的远征成员配置回调必须保持不可达"
            )
            batch_source = (ROOT / "_src/MATR.Android/Agent/ExpeditionBatchCallbacks.cs").read_text(encoding="utf8")
            assert '"E_FlowerTeamSelect":{"action":{"type":"Click"' in batch_source, (
                "刷花选队必须继续由真实点击覆盖，不能退回兼容回调"
            )
            for callback in (
                "NaibanOutfitSelectionAction", "NaibanFilterClickAction",
                "NaibanFindSwordAction", "NaibanOutfitLogAction",
            ):
                assert callback in registered_agent_callbacks()

            references = {}
            for path in bundle.namelist():
                if not path.startswith("resource/base/pipeline/") or not path.endswith(".json"):
                    continue
                pipeline_name = Path(path).stem
                for node_name, node in json.loads(bundle.read(path)).items():
                    recognition = node.get("recognition", {})
                    if recognition.get("type") == "Custom":
                        name = recognition.get("param", {}).get("custom_recognition")
                        references.setdefault(name, []).append((pipeline_name, node_name))
                    action = node.get("action", {})
                    if action.get("type") == "Custom":
                        name = action.get("custom_action")
                        references.setdefault(name, []).append((pipeline_name, node_name))
            unresolved = {name for name in references if name and name not in registered_agent_callbacks()}
            assert unresolved == {
                "ExpeditionConfiguredMembersAction",
                "ExpeditionConfiguredMembersRecognition",
                "SelectFlowerTeamAction",
                "SwordBookScanAction",
            }, f"出现未登记的可达自定义回调：{sorted(unresolved)}"
            assert {name for name, uses in references.items()
                    if name in unresolved
                    and any(p in {"SwordBook", "UpdateData", "Warehouse"} for p, _ in uses)} == {
                "SwordBookScanAction",
            }, "数据更新、刀帐和仓库回调必须仅存在于未导入的桌面 pipeline"

    tasks = [task for part in fragments for task in part.get("task", [])]
    assert [task["name"] for task in tasks] == [
        "唤醒本丸", "常驻作战", "活动综合", "刀解清仓", "习合搓糖", "刷花回气", "一键日课", "自定编队", "本丸后勤", "更新数据"
    ]
    daily, formation = tasks[6:8]
    assert daily["entry"] == "DailyTask" and formation["entry"] == "FormationConfig"
    assert "DT_ProjectRouter" not in daily["pipeline_override"]
    assert formation["option"] == ["FC_选择预设"]
    for callback in ("FormationConfigAction", "FormationFilterClickAction", "FormationFindSwordAction",
                     "FormationEquipStateMachine", "ForgeCapacityCheckAction", "DrillDangerCheckAction",
                     "MixFindAllowedMaterialAction"):
        assert f'MaaAgentServerRegisterCustomAction("{callback}"' in (ROOT / "_src/MATR.Android/Agent/TaskActions.cs").read_text(encoding="utf8")
    daily_base = json.loads((ROOT / "assets/resource/base/pipeline/DailyTask.json").read_bytes())
    assert daily_base["DailyTask"]["anchor"].items() <= daily["pipeline_override"]["DailyTask"]["anchor"].items()
    assert not tasks[0].get("option")
    assert tasks[8]["option"] == ["进入后勤倒计时等待后熄屏"]
    assert tasks[9]["entry"] == "UpdateData" and tasks[9]["option"] == ["触发间隔"]
    options = {}
    for part in fragments:
        current = part.get("option", {})
        assert not options.keys() & current.keys()
        options.update(current)
    catalog_field = next(item for item in options["FC_选择预设"]["inputs"] if item["name"] == "catalog")
    choices = json.loads(catalog_field["default"])
    assert set(choices["sword"]) == {s["name"] for s in catalog if s.get("name")}
    assert choices["equip"]["轻步兵"] == "轻步" and choices["treasure"]["锷・月下梅树透图"] == "月下"
    daily_switches = {
        "安卓日课同步远征", "DT_登录奖励", "DT_暖心礼包", "DT_合成",
        "DT_刀解锻刀", "DT_演练", "DT_收取奖励", "DT_领取邮件",
    }
    assert all(options[name]["type"] == "switch" for name in daily_switches)
    assert options["DT_领取日常奖励"]["default_case"] == ["Yes"]
    assert all(options[name]["type"] == "checkbox" for name in (
        "DT_领取日常奖励", "DT_领取月常奖励", "DT_领取主线奖励", "DT_领取活动奖励", "DT_邮件类别"
    ))
    assert options["DT_锻刀"]["default_case"] == options["DT_刀解"]["default_case"] == "No"
    assert options["安卓日课同步远征"]["cases"][0]["pipeline_override"]["E_ClickBackToHome"]["next"] == ["Expedition"]
    settings = fragments[0]
    sections = settings["setting"]
    assert [section["label"] for section in sections] == [
        "客户端类型", "运行设置", "刀解/合成/习合许可名单", "无响应时自动重启", "检测到顶号后自动结束任务", "刀剑掉落播报", "后勤配置"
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
    runtime = options["运行设置"]
    assert runtime["type"] == "input"
    assert [
        (field["name"], field["default"], field["pipeline_type"]) for field in runtime["inputs"]
    ] == [
        ("pre_delay", "100", "int"),
        ("post_delay", "100", "int"),
        ("rate_limit", "500", "int"),
    ]
    assert runtime.get("pipeline_override", {}) == {}, "运行设置不能生成逐 node 的运行期覆盖"
    with ZipFile(apk) as packaged_apk:
        with ZipFile(io.BytesIO(packaged_apk.read("assets/pi.zip"))) as runtime_bundle:
            packaged_defaults = json.loads(runtime_bundle.read("resource/base/default_pipeline.json"))["Default"]
            assert packaged_defaults["pre_delay"] == 100
            assert packaged_defaults["post_delay"] == 100
            assert packaged_defaults["rate_limit"] == 500
    timing_source = (ROOT / "_src/MaaFwApp/app/src/main/java/com/aliothmoon/maafw/project/RuntimeTimingDefaults.kt").read_text(encoding="utf8")
    assert 'OPTION_NAME = "运行设置"' in timing_source
    assert '"resource/base/default_pipeline.json"' in timing_source
    assert "AtomicMoveNotSupportedException" in timing_source or "ATOMIC_MOVE" in timing_source
    screen_option = options["进入后勤倒计时等待后熄屏"]
    assert screen_option["default_case"] == "Yes"
    assert screen_option["cases"][0]["pipeline_override"]["MatrAndroidExpeditionPlan"]["attach"] == {
        "screen_off_after_wait": True
    }
    assert screen_option["cases"][1]["pipeline_override"]["MatrAndroidExpeditionPlan"]["attach"] == {
        "screen_off_after_wait": False
    }
    assert options["RefreshInterval"]["inputs"][0]["default"] == "600"
    assert options["安卓作战同步远征"]["label"] == "同步后勤"
    sortie_sync = yes("安卓作战同步远征")["pipeline_override"]
    assert sortie_sync["E_CheckTimerExpired"] == {
        "enabled": True, "next": ["MatrAndroidBattleExpeditionStart"]
    }
    assert sortie_sync["S_IsHome"]["next"][0] == "MatrAndroidBattleExpeditionDue"
    drag_captain_source = (ROOT / "_src/MATR.Android/Agent/DragCaptainCallbacks.cs").read_text(encoding="utf8")
    assert "value.Split('/', 2)[0].Trim()" in drag_captain_source
    for prefix in ("S", "A"):
        minimum = options[f"{prefix}_资源下限"]["pipeline_override"]
        limit = options[f"{prefix}_最多制作次数"]["pipeline_override"]
        assert minimum["EQC_CheckCraftResources"]["recognition"]["param"][
            "custom_recognition_param"
        ] == {"mode": "resource", "minimum": "{minimum}"}
        assert limit["EQC_CheckCraftLimit"]["recognition"]["param"][
            "custom_recognition_param"
        ] == {"mode": "count", "limit": "{limit}"}
    assert options["D_OnlyAllowedSwords"]["default_case"] == "No"
    assert yes("D_OnlyAllowedSwords")["pipeline_override"]["D_ClickDisassembleSelectAll"]["enabled"] is False
    activity_task = tasks[2]
    expected_activity_options = [
        "安卓活动次数",
        "自动选择活动",
        "安卓选择活动",
        "A_首次出阵前执行自定编队",
        "A_选择部队",
        "A_部队记录",
        "A_疲劳处理",
        "A_重伤处理",
        "A_换队长",
        "A_补充刀装",
        "A_自动行军",
        "A_同步后勤",
    ]
    assert activity_task["option"] == expected_activity_options
    for task, prefix in [(tasks[1], "S"), (activity_task, "A")]:
        switch = prefix + "_首次出阵前执行自定编队"
        assert task["option"].index(switch) + 1 == task["option"].index(prefix + "_选择部队")
        assert options[switch]["default_case"] == "No"
        assert yes(switch)["option"] == ["FC_选择预设"]
        assert "SP_InitialFormation" not in task["pipeline_override"]
    assert all(name in options for name in expected_activity_options[1:])
    assert activity_task["entry"] == "MatrAndroidActivityEntry"
    times = options["安卓活动次数"]
    assert times["label"] == "重复次数"
    field, = times["inputs"]
    assert field["default"] == "1" and field["pipeline_type"] == "int"
    for name in ("MatrAndroidActivityRound", "TT_CheckTargetSword", "TT_CheckNonTargetSword"):
        assert times["pipeline_override"][name] == {"max_hit": "{" + field["name"] + "}"}
    routes = activity_task["pipeline_override"]
    assert "RB_HalfRoundDone" not in routes
    assert {
        name for name, node in routes.items()
        if node.get("next") == [activity_task["entry"]]
    } == {
        "HK_TerminateRound", "HE_TerminateRound", "RB_TerminateRound",
        "HP_TerminateRound", "HP_RoundReturned", "U_ContinueNextRoundDone",
        "U_EndAfterReturnHome", "EC_TerminateRound", "EC_RoundComplete",
        "TT_CheckRoundComplete", "TT_VerifyNonTargetSilhouettePopup",
    }
    assert len(options["安卓选择活动"]["cases"]) == 7
    activity_sync = yes("A_同步后勤")["pipeline_override"]
    assert activity_sync["AC_SyncLogistics"]["next"] == ["MatrAndroidBattleExpeditionStart"]
    assert activity_sync["E_AllTeamsBusy"] == {
        "action": "DoNothing",
        "next": ["E_TimerStart"],
    }
    assert activity_sync["E_TimerStart"]["next"] == ["MatrAndroidBattleCloseExpedition"]
    assert activity_sync["E_CheckTimerExpired"]["enabled"] is True
    activity_prefixes = {
        "沉眠于地下的千两箱": "U_",
        "海陆联队": "RB_",
        "秘宝之里": "HP_",
        "百鬼强化": "HE_",
        "百鬼迎击": "HK_",
        "江户潜入": "EC_",
        "战术强化": "TT_",
    }
    for activity in options["安卓选择活动"]["cases"]:
        settings = activity["pipeline_override"]["MatrAndroidActivitySettings"]
        assert settings["attach"]["prefix"] == activity_prefixes[activity["name"]]
    supply_case = next(case for case in options["A_补充刀装"]["cases"] if case["name"] == "Yes")
    craft_case = next(case for case in options["A_刀装不足时自动制作"]["cases"] if case["name"] == "Yes")
    assert supply_case["pipeline_override"]["AC_SupplyEquipment"]["enabled"] is True
    assert craft_case["pipeline_override"]["EquipCraft"]["enabled"] is True
    assert flower["FB_IsSwordSelect"]["action"]["custom_action"] == "FlowerBrushSwordSelectionAction"
    assert options["安卓刷花次数"]["inputs"][0]["default"] == "1"
    desktop = json.loads((ROOT / "assets/interface.json").read_bytes())
    activity_entries = {
        case["pipeline_override"]["Activity"]["next"][0]
        for case in desktop["option"]["选择活动"]["cases"] if case["name"] != "当前活动"
    }
    for task_list, entry in ((desktop["task"], "Activity"), (tasks, "MatrAndroidActivityEntry")):
        assert [task["entry"] for task in task_list if task["name"] == "活动综合"] == [entry]
        assert all(task["entry"] not in activity_entries for task in task_list), "活动只能在活动综合中选择"
    assert interface["version"] == (expected_version or desktop["version"])
    assert interface["mirrorchyan_rid"] == "MATR"
    assert interface["github"] == "https://github.com/NotZoruak/MATR"
    selection = options["安卓选择活动"]
    assert selection["default_case"] == "沉眠于地下的千两箱"
    underground = next(case for case in selection["cases"] if case["name"] == selection["default_case"])
    assert underground["pipeline_override"]["Activity"]["next"] == ["Underground"]
    assert selection["label"] == "选择活动"
    expected = [case.get("label", case["name"]) for case in desktop["option"]["选择活动"]["cases"]
                if case["name"] != "当前活动"]
    assert [case["label"] for case in selection["cases"]] == expected
    desktop_activity_case_names = {
        "沉眠于地下的千两箱": "沉眠于地下的千两箱",
        "海陆联队": "联队战",
        "秘宝之里": "秘宝之里",
        "百鬼强化": "对大规模作战强化计划",
        "百鬼迎击": "对百鬼夜行迎击作战",
        "江户潜入": "江户城潜入调查",
        "战术强化": "战术强化训练",
    }
    for activity in selection["cases"]:
        desktop_case = next(case for case in desktop["option"]["选择活动"]["cases"]
                            if case["name"] == desktop_activity_case_names[activity["name"]])
        expected = ["TT_启用固定位置" if key == "TT_固定位置" else key for key in desktop_case["option"]]
        assert activity["option"] == expected, activity["name"]
        for node_name, expected_override in desktop_case.get("pipeline_override", {}).items():
            assert activity.get("pipeline_override", {}).get(node_name) == expected_override, (
                activity["name"], node_name
            )
    for team in "一二三四五":
        definition = options["部队" + team]
        assert definition["default_case"] == "休息"
        assert not definition.get("is_searchable") and len(definition["cases"]) == 21
        assert next(c for c in definition["cases"] if c["name"] == "休息")["label"] == "休息"
    for index, entry in [(3, "Disassemble"), (4, "NewMix"), (5, "FlowerBrush")]:
        original = next(task for task in desktop["task"] if task["entry"] == entry)
        expected_options = original["option"].copy()
        if entry == "NewMix":
            for key in ("NM_OnlyAllowedSwords", "NM_IncludeLockedSwords"):
                assert options[key]["default_case"] == "No"
                assert options[key]["cases"] == desktop["option"][key]["cases"]
        elif entry == "FlowerBrush":
            expected_options.remove("FB_选择阵形")
            expected_options.insert(0, "安卓刷花次数")
        assert tasks[index]["option"] == expected_options
    names = {s["name"] for s in catalog if not s.get("typeOnly")}
    fields = {field["name"]: field for field in options["TT_目标刀剑"]["inputs"]}
    by_type = json.loads(fields["catalog"]["default"])
    assert len(by_type) == 8 and {name for group in by_type.values() for name in group} == names
    assert json.loads(fields["swords"]["default"]) == json.loads(desktop["option"]["TT_目标刀剑"]["inputs"][0]["default"])
    assert options["TT_目标刀剑"]["pipeline_override"]["MatrAndroidActivitySettings"]["attach"] == {"target_swords": "{swords}"}
    assert [case["name"] for case in options["U_层数选择"]["cases"]] == ["不启用"] + [str(i) for i in range(1, 100)]
    toggle = options["TT_启用固定位置"]
    assert toggle["type"] == "switch" and toggle["default_case"] == "No"
    assert yes("TT_启用固定位置")["option"] == ["TT_固定位置"]
    assert not next(c for c in toggle["cases"] if c["name"] == "No").get("option")
    positions = options["TT_固定位置"]
    assert positions["default_case"] == "（1，1）"
    assert len(positions["cases"]) == 9
    assert positions["cases"] == desktop["option"]["TT_固定位置"]["cases"][1:]
    assert len(options["RB_换队配置"]["inputs"][0]["default"]) == 9
    allow_section = next(
        section for section in sections if section["label"] == "刀解/合成/习合许可名单"
    )
    for keys, prefix, selected in [
        (allow_section["option"], "allow_sword", set(defaults)),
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
    if len(sys.argv) not in (2, 3):
        raise SystemExit("用法：python test_android_bundle.py <APK 路径> [预期版本]")
    verify(Path(sys.argv[1]), sys.argv[2] if len(sys.argv) == 3 else None)
