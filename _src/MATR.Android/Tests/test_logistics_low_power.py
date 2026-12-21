import json
from pathlib import Path


root = Path(__file__).parents[3]
android_pipeline = json.loads(
    (root / "assets/resource/android/pipeline/MatrAndroidLogistics.json").read_text(encoding="utf-8")
)
logistics_task = json.loads(
    (root / "assets/resource/android/tasks/logistics.json").read_text(encoding="utf-8")
)["task"][0]
desktop_pipeline = json.loads(
    (root / "assets/resource/base/pipeline/Expedition.json").read_text(encoding="utf-8")
)

entry = android_pipeline["MatrAndroidLogisticsEntry"]
assert entry["action"]["custom_action_param"] == {"standalone": True}

resume = android_pipeline["MatrAndroidLogisticsStartClient"]
assert resume["action"]["custom_action"] == "MatrStartLogisticsClient"
assert resume["next"] == ["WH_MainHub"]
assert logistics_task["pipeline_override"]["WH_RestartGame"]["action"]["custom_action"] == "MatrRestartGame"

assert desktop_pipeline["E_SmartWait"]["next"] == ["Expedition"]
assert "low_power" not in desktop_pipeline["E_SmartWait"].get("action", {}).get(
    "custom_action_param", {}
)

print("安卓独立后勤低耗入口与桌面远征等待链隔离检查通过")
