"""验证仓内宿主的源码登记和构建目录边界。"""

import hashlib
import json
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from verify_host import verify


class HostSourceTests(unittest.TestCase):
    def test_host(self):
        with tempfile.TemporaryDirectory() as folder:
            meta = Path(folder)
            host = meta / "host"
            output = host / "build-logic/convention/build"
            output.mkdir(parents=True)
            (output / "generated.class").touch()
            marker = host / ".matr-upstream-commit"
            marker.write_bytes(b"base")
            (meta / "upstream.json").write_bytes(b'{"commit":"base"}')
            (meta / "host-baseline.json").write_bytes(b'{"commit":"base","files":{}}')
            bridge = host / "WakeUnlockAgentBridge.kt"
            digest = hashlib.sha256(b"test").hexdigest()
            (meta / "host-changes.json").write_text(
                json.dumps({bridge.name: digest}), encoding="utf-8")
            with self.assertRaisesRegex(ValueError, bridge.name):
                verify(host, meta)
            bridge.write_bytes(b"test")
            self.assertEqual(verify(host, meta), 1)
            bridge.write_bytes(b"changed")
            with self.assertRaisesRegex(ValueError, "内容变化"):
                verify(host, meta)
            bridge.write_bytes(b"test")
            (host / "Unknown.kt").touch()
            with self.assertRaisesRegex(ValueError, "Unknown.kt"):
                verify(host, meta)
            marker.write_bytes(b"other")
            with self.assertRaisesRegex(ValueError, "基线"):
                verify(host, meta)


if __name__ == "__main__":
    unittest.main()
