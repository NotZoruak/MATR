"""测试桌面发布包的版本写入与独立成品校验。"""

import json
import unittest

from release_version import ROOT, render_interface
from verify_release import verify_interface


class ReleaseVersionTests(unittest.TestCase):
    def test_only_top_level_release_fields_change(self):
        source = {
            "version": "v1.0.0",
            "custom_title": "MATR v1.0.1-beta.2 | 狐狐小助手",
            "resource": [{"version": "v1.0.0", "custom_title": "保持原样"}],
            "description": "MATR v1.0.0",
        }
        for tag in ("v1.1.0-beta.10", "v1.1.0"):
            with self.subTest(tag=tag):
                result = render_interface(json.dumps(source).encode(), tag)
                verify_interface(result, tag)
                self.assertEqual(json.loads(result), {
                    **source, "version": tag, "custom_title": f"MATR {tag} | 狐狐小助手"
                })

    def test_real_interface_can_be_packaged_without_version_commit(self):
        path = ROOT / "assets/interface.json"
        before = path.read_bytes()
        data = render_interface(before, "v9.9.9-beta.10")
        verify_interface(data, "v9.9.9-beta.10")
        self.assertEqual(data, render_interface(data, "v9.9.9-beta.10"))
        self.assertEqual(path.read_bytes(), before)

    def test_invalid_tag_or_title_cannot_be_packed(self):
        source = {"version": "v1.0.0", "custom_title": "MATR v1.0.0"}
        for tag in ("v01.2.3", "v1.2.3-rc.1", "v1.2.3-beta.01", "1.2.3"):
            with self.subTest(tag=tag), self.assertRaises(ValueError):
                render_interface(json.dumps(source).encode(), tag)
        source["custom_title"] = "未配置版本"
        with self.assertRaises(ValueError):
            render_interface(json.dumps(source).encode(), "v1.2.3")

    def test_verifier_rejects_wrong_metadata_without_rewriting_it(self):
        tag = "v1.1.0-beta.10"
        for version, title in (("v1.1.0-beta.9", f"MATR {tag}"),
                               (tag, f"MATR v1.1.0-beta.9 | {tag}")):
            with self.subTest(version=version, title=title), self.assertRaises(ValueError):
                verify_interface(json.dumps({"version": version, "custom_title": title}), tag)


if __name__ == "__main__":
    unittest.main()
