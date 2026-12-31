"""验证公告范围、分组和排除规则，不创建提交或 tag。"""

import shutil
import unittest

from format_release_notes import format_notes
from generate_release_notes import previous_tag, run


class ReleaseNotesTests(unittest.TestCase):
    def test_release_section_titles(self):
        body = "### 新增\n### 修复\n### 优化\n### 依赖更新\n## New Contributors\n### 文档"
        notes = format_notes(body, "v1.1.1", "v1.1.0", "https://mirrorchyan.com")
        self.assertEqual([line for line in notes.splitlines() if line.startswith("#")], [
            "### v1.1.1", "#### 新增", "#### 修复", "#### 优化", "#### 依赖更新",
            "#### New Contributors", "### 文档",
        ])

    def test_stable_skips_all_betas(self):
        tags = ["v1.0.0", "v1.0.1", "v1.1.0-beta.10", "v1.1.0", "v2.0.0"]
        self.assertEqual(previous_tag("v1.1.0", tags), "v1.0.1")

    def test_first_beta_uses_stable(self):
        tags = ["v1.0.1-beta.5", "v1.0.1", "v1.1.0-beta.1", "v1.1.0-rc.1"]
        self.assertEqual(previous_tag("v1.1.0-beta.1", tags), "v1.0.1")

    def test_beta_order_is_numeric(self):
        tags = ["v1.0.1", "v1.1.0-beta.10", "v1.1.0-beta.9", "v1.1.0-beta.12"]
        self.assertEqual(previous_tag("v1.1.0-beta.11", tags), "v1.1.0-beta.10")

    def test_missing_base(self):
        self.assertIsNone(previous_tag("v1.0.0", ["v1.0.0-beta.1", "other"]))

    @unittest.skipUnless(shutil.which("git-cliff"), "模板测试需要 git-cliff")
    def test_template(self):
        args = ["git-cliff", "--offline", "--no-exec", "--config", ".github/cliff.toml"]
        for message in (
            "feat(Task.json): 增加选项", "🐛 fix(View.cs): 修复闪退",
            "chore(deps): 升级依赖", "perf: 减少等待", "refactor(user): 简化设置",
            "refactor(Task.cs): 内部重构", "docs: 文档", "style: 排版",
            "test: 新测试", "ci: 工作流", "chore: 版本维护", "fix(upload.yml): 上传",
            "fix(TaskTests.cs): 测试", "feat: 跳过标题 [skip changelog]",
            "fix: 跳过正文\n\n说明\n[skip changelog]",
        ):
            args.extend(["--with-commit", message])
        body = run(*args, "HEAD..HEAD")
        self.assertEqual([line for line in body.splitlines() if line], [
            "### 新增", "* 增加选项", "### 修复", "* 修复闪退",
            "### 依赖更新", "* 升级依赖", "### 优化", "* 减少等待", "* 简化设置",
        ])


if __name__ == "__main__":
    unittest.main()
