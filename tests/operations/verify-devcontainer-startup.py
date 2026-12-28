#!/usr/bin/env python3
"""Verify devcontainer startup ordering and failures without downloading tools or assets."""

import json
import os
from pathlib import Path
import shlex
import subprocess
import tempfile
import unittest


SOURCE = Path(__file__).resolve().parents[2] / ".devcontainer"
LIST = "dotnet tool list --global"
ASPIRE = "dotnet tool install --global Aspire.Cli --version 13.6.5 --allow-downgrade"
SETUP = "aspire setup"
CLIENT = "pwsh -NoProfile -File scripts/setup-client.ps1"
RESTORE = "dotnet restore HomeDeskGo.slnx"
EF = "dotnet tool install --global dotnet-ef --version 10.*"
STUB = """#!/bin/sh
call="${0##*/} $*"
printf '%s\\n' "$call" >> calls.txt
if [ "$call" = "$FAIL_AT" ]; then exit 23; fi
if [ "$call" = "dotnet tool list --global" ]; then printf '%s\\n' "$INSTALLED"; fi
"""


class DevcontainerStartupTests(unittest.TestCase):
    def check_startup(self, expected, installed="", fail_at=""):
        with tempfile.TemporaryDirectory(prefix="homedeskgo-startup-") as directory:
            root = Path(directory)
            (root / ".devcontainer").mkdir()
            (root / ".devcontainer/post-create.sh").write_bytes((SOURCE / "post-create.sh").read_bytes())
            tools = root / "bin"
            tools.mkdir()
            for name in ("dotnet", "aspire", "pwsh"):
                stub = tools / name
                stub.write_bytes(STUB.encode())
                stub.chmod(0o755)
            configuration = json.loads((SOURCE / "devcontainer.json").read_text())
            environment = dict(os.environ, HOME=directory, INSTALLED=installed, FAIL_AT=fail_at,
                               PATH=f"{tools}{os.pathsep}{os.environ['PATH']}")
            result = subprocess.run(shlex.split(configuration["postCreateCommand"]), cwd=root,
                                    env=environment, text=True, capture_output=True)
            self.assertEqual(23 if fail_at else 0, result.returncode, result.stderr)
            self.assertEqual(expected, (root / "calls.txt").read_text().splitlines())

    def test_first_run_and_failure_propagation(self):
        steps = [LIST, ASPIRE, SETUP, CLIENT, RESTORE, EF]
        self.check_startup(steps)
        for index, step in enumerate(steps):
            with self.subTest(step=step):
                self.check_startup(steps[:index + 1], fail_at=step)

    def test_existing_tools(self):
        ef = "dotnet-ef  10.0.0  dotnet-ef"
        self.check_startup([LIST, SETUP, CLIENT, RESTORE], f"aspire.cli  13.6.5  aspire\n{ef}")
        self.check_startup([LIST, ASPIRE, SETUP, CLIENT, RESTORE], f"aspire.cli  13.6.4  aspire\n{ef}")


if __name__ == "__main__":
    unittest.main()
