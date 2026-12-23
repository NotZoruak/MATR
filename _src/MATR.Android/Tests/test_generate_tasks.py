"""检查公共选项变更和安卓差异规则，所有写入限于临时目录。"""

import json
import sys
import tempfile
import unittest
from pathlib import Path

ANDROID = Path(__file__).resolve().parents[1]
ASSETS = ANDROID.parents[1] / "assets"
sys.path.insert(0, str(ANDROID))
from generate_tasks import generate, project, unique, validate


class TaskGenerationTests(unittest.TestCase):
    def setUp(self):
        self.common = json.loads((ASSETS / "interface.json").read_bytes())

    def fragment(self, name):
        path = ASSETS / "resource/android/tasks" / f"{name}.json"
        part = json.loads(path.read_bytes())
        project(self.common, name, part)
        return part

    def test_shared_order(self):
        roots = unique(self.common["task"], "entry", "Sortie")["option"]
        roots.reverse()
        keys = self.fragment("sortie")["task"][0]["option"]
        self.assertEqual(keys[:2], ["安卓常驻作战次数", "安卓作战同步远征"])
        self.assertIn("S_首次出阵前执行自定编队", keys)
        self.assertEqual(keys[-1], "过去/异去")

    def test_shared_defaults(self):
        options = self.common["option"]
        options["客户端类型"]["default_case"] = "其它"
        options["其它客户端包名"]["inputs"][0]["default"] = "test.example"
        options["检测到顶号后结束任务"]["default_case"] = "Yes"
        result = self.fragment("global-settings")["option"]
        self.assertEqual(result["客户端类型"]["default_case"], "其它")
        self.assertEqual(result["其它客户端包名"]["inputs"][0]["default"], "test.example")
        self.assertEqual(result["检测到顶号后结束任务"]["default_case"], "Yes")

    def test_invalid_sources(self):
        roots = unique(self.common["task"], "entry", "Disassemble")["option"]
        for key in ("不存在的选项", roots[0]):
            roots.append(key)
            with self.assertRaises(ValueError):
                self.fragment("disassemble")
            roots.pop()

    def test_imports_and_references(self):
        with tempfile.TemporaryDirectory() as folder:
            output = Path(folder)
            generate(ASSETS, output)
            self.assertTrue((output / "daily-task.json").exists())
            self.assertNotIn("NM_OnlyAllowedSwords", self.fragment("new-mix")["task"][0]["option"])
            self.assertNotIn("FB_选择阵形", self.fragment("flower-brush")["task"][0]["option"])
            self.assertIn("安卓选择活动", self.fragment("activity")["task"][0]["option"])
        with tempfile.TemporaryDirectory() as folder:
            output = Path(folder)
            (output / "a.json").write_bytes(b'{"option":{"a":{"cases":[{"option":["b"]}]}}}')
            with self.assertRaises(ValueError):
                validate(output)
            (output / "b.json").write_bytes(b'{"option":{"b":{}}}')
            validate(output)
            (output / "c.json").write_bytes(b'{"option":{"a":{}}}')
            with self.assertRaises(ValueError):
                validate(output)


if __name__ == "__main__":
    unittest.main()
