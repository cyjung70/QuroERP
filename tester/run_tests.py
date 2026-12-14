"""Runs the Tester in the order of tester/docs/architecture.md "실행 환경": the parallel group, then the serial group.

    uv run playwright install chromium         # once, before the first E2E run (the CI tester job does the same)
    uv run python run_tests.py                 # every layer but migration
    uv run python run_tests.py "api or scenario"

The marker expression narrows both groups. Each group writes its own JUnit XML and HTML report to tester/reports/.
Exit code: 0 when both groups pass (a group with no tests counts as passed), else the first failing code.
"""

from __future__ import annotations

import sys
from pathlib import Path

import pytest

NO_TESTS = 5
REPORTS = Path(__file__).resolve().parent / "reports"


def run(name: str, marker: str, *extra: str) -> int:
    code = pytest.main(
        [
            "-m",
            marker,
            f"--junitxml={REPORTS / f'junit-{name}.xml'}",
            f"--html={REPORTS / f'report-{name}.html'}",
            "--self-contained-html",
            *extra,
        ]
    )
    return 0 if code == NO_TESTS else int(code)


def main(argv: list[str]) -> int:
    scope = f"({argv[0]}) and not migration" if argv else "not migration"
    REPORTS.mkdir(exist_ok=True)
    parallel = run("parallel", f"({scope}) and not serial", "-n", "auto")
    serial = run("serial", f"({scope}) and serial")
    return parallel or serial


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
