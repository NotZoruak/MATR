"""验证安卓混编上下文不会缓存会被 MaaFW 远程任务器替换的控制器句柄。"""

import re
import unittest
from pathlib import Path


ROOT = Path(__file__).resolve().parents[3]
SOURCE = ROOT / "_src/MATR.Android/Agent/Mix/NewMixExecutionCallbacks.cs"


def android_mix_context_source() -> str:
    """截取 AndroidMixContext 的源码，避免匹配到其他回调类。"""
    text = SOURCE.read_text(encoding="utf-8")
    start = text.index("internal sealed class AndroidMixContext")
    opening = text.index("{", start)
    depth = 0
    for index in range(opening, len(text)):
        if text[index] == "{":
            depth += 1
        elif text[index] == "}":
            depth -= 1
            if depth == 0:
                return text[start : index + 1]
    raise AssertionError("AndroidMixContext 花括号不匹配")


class AndroidControllerLifetimeTests(unittest.TestCase):
    def test_context_does_not_cache_controller_handle(self):
        body = android_mix_context_source()
        self.assertIsNone(
            re.search(r"readonly\s+nint\s+_controller", body),
            "远程控制器每次获取都会替换并释放旧对象，不能缓存到字段",
        )

    def test_controller_is_acquired_immediately_before_native_use(self):
        body = android_mix_context_source()
        self.assertIn("private nint AcquireController()", body)
        self.assertIn("MaaTaskerGetController(_tasker)", body)
        self.assertIn("var controller = AcquireController();", body)
        self.assertGreaterEqual(body.count("var controller = RequireController();"), 4)
        for operation in (
            "MaaControllerPostScreencap",
            "MaaControllerCachedImage",
            "LogisticsPostClick",
            "MaaControllerPostTouchDown",
            "MaaControllerPostTouchMove",
            "MaaControllerPostTouchUp",
        ):
            self.assertNotIn(f"{operation}(_controller", body, operation)
            self.assertRegex(body, rf"{operation}\((?:[^)\n]*,\s*)?controller\b", operation)


if __name__ == "__main__":
    unittest.main()
