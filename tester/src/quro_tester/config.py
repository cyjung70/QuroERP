"""Settings from environment variables (tester/docs/architecture.md "환경변수").

Values never live in the repository: locally they come from tester/.env (not committed), in CI from secrets.
Error messages name a missing variable, never a value.
"""

from __future__ import annotations

import os
from dataclasses import dataclass
from pathlib import Path

COUNTRIES = ("US", "KR")
ENV_FILE = Path(__file__).resolve().parents[2] / ".env"


class SettingsError(Exception):
    """A setting is missing or not valid. The run stops."""


@dataclass(frozen=True)
class Settings:
    api_url: str
    web_url: str | None
    company_code: str
    user: str
    password: str
    initial_password: str | None
    db: str | None
    langs: tuple[str, ...]
    country: str
    auth_rate_limit: int
    api_http_url: str | None

    @property
    def default_lang(self) -> str:
        return self.langs[0]


def load_env_file(path: Path = ENV_FILE) -> None:
    """Reads KEY=VALUE lines into the environment. Variables already set win, so CI secrets are never replaced."""
    if not path.is_file():
        return
    for raw in path.read_text(encoding="utf-8").splitlines():
        line = raw.strip()
        if not line or line.startswith("#") or "=" not in line:
            continue
        key, value = line.split("=", 1)
        key = key.strip().removeprefix("export ").strip()
        value = value.strip()
        if len(value) >= 2 and value[0] == value[-1] and value[0] in "\"'":
            value = value[1:-1]
        os.environ.setdefault(key, value)


def load_settings(env: dict[str, str] | None = None) -> Settings:
    source = os.environ if env is None else env

    def get(name: str) -> str | None:
        value = source.get(name, "").strip()
        return value or None

    def required(name: str) -> str:
        value = get(name)
        if value is None:
            raise SettingsError(f"Environment variable {name} is not set")
        return value

    country = (get("QURO_COUNTRY") or "US").upper()
    if country not in COUNTRIES:
        raise SettingsError(f"QURO_COUNTRY must be one of {', '.join(COUNTRIES)}")

    langs = tuple(lang.strip() for lang in (get("QURO_LANGS") or "ko,en").split(",") if lang.strip())
    if not langs:
        raise SettingsError("QURO_LANGS has no language")

    rate_limit = get("QURO_AUTH_RATE_LIMIT") or "120"
    if not rate_limit.isdigit() or int(rate_limit) < 1:
        raise SettingsError("QURO_AUTH_RATE_LIMIT must be a positive whole number")

    return Settings(
        api_url=required("QURO_API_URL").rstrip("/"),
        web_url=(get("QURO_WEB_URL") or "").rstrip("/") or None,
        company_code=(get("QURO_COMPANY_CODE") or "QT1").upper(),
        user=required("QURO_TEST_USER"),
        password=required("QURO_TEST_PASSWORD"),
        initial_password=get("QURO_TEST_INITIAL_PASSWORD"),
        db=get("QURO_TEST_DB"),
        langs=langs,
        country=country,
        auth_rate_limit=int(rate_limit),
        api_http_url=(get("QURO_API_HTTP_URL") or "").rstrip("/") or None,
    )
