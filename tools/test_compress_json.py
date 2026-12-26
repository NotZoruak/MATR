"""验证流水线和选项覆盖使用相同的数组排版规则。"""

import json
import unittest

from compress_json import fmt


class ArrayFormattingTests(unittest.TestCase):
    def test_branch_arrays(self):
        for field in ("next", "on_error"):
            for count in (1, 2, 4, 5, 6):
                with self.subTest(field=field, count=count):
                    names = [f"Route{i}" for i in range(count)]
                    node = {field: names}
                    data = {"pipeline_override": {"Entry": node}}
                    for value in (node, data):
                        self.assertEqual(fmt(value), json.dumps(value, ensure_ascii=False, indent=2))

    def test_empty_and_other_arrays(self):
        self.assertEqual(fmt({"next": [], "on_error": []}), '{\n  "next": [],\n  "on_error": []\n}')
        self.assertEqual(fmt({"roi": [1, 2, 3, 4]}), '{\n  "roi": [1, 2, 3, 4]\n}')
        self.assertEqual(fmt(["A"] * 5), '["A", "A", "A", "A", "A"]')
        self.assertEqual(fmt(["A"] * 6), json.dumps(["A"] * 6, indent=2))
