"""Спільні засоби сценаріїв перевірки: HTTP-клієнт, читання .env, виклик docker compose."""
import json
import pathlib
import ssl
import subprocess
import sys
import time
import urllib.error
import urllib.request

ROOT = pathlib.Path(__file__).resolve().parent.parent
WEB = "https://127.0.0.1:8443"
HTTP_REDIRECT = "http://127.0.0.1:8081"
INSECURE = ssl.create_default_context()
INSECURE.check_hostname = False
INSECURE.verify_mode = ssl.CERT_NONE   # самопідписаний сертифікат стенда


def env():
    values = {}
    for line in (ROOT / ".env").read_text(encoding="utf-8").splitlines():
        if "=" in line and not line.startswith("#"):
            key, value = line.split("=", 1)
            values[key] = value
    return values


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        return None


def request(method, url, body=None, token=None, headers=None, follow=True, timeout=15):
    """Повертає (код, заголовки, тіло-текст); код 0 - мережева помилка."""
    all_headers = dict(headers or {})
    if body is not None:
        all_headers.setdefault("Content-Type", "application/json")
    if token:
        all_headers["Authorization"] = f"Bearer {token}"
    data = json.dumps(body).encode() if body is not None and not isinstance(body, bytes) else body
    req = urllib.request.Request(url, data, all_headers, method=method)
    handlers = [urllib.request.HTTPSHandler(context=INSECURE)]
    if not follow:
        handlers.append(NoRedirect())
    opener = urllib.request.build_opener(*handlers)
    try:
        with opener.open(req, timeout=timeout) as response:
            return response.status, dict(response.headers), response.read().decode("utf-8", "replace")
    except urllib.error.HTTPError as error:
        return error.code, dict(error.headers), error.read().decode("utf-8", "replace")
    except (urllib.error.URLError, OSError) as error:
        return 0, {}, str(error)


def api(method, path, body=None, token=None, base=WEB):
    status, headers, text = request(method, f"{base}/api/v1{path}", body, token)
    try:
        data = json.loads(text) if text else None
    except ValueError:
        data = text
    return status, data


def login(email=None, password=None):
    values = env()
    status, data = api("POST", "/auth/login", {
        "email": email or values.get("ADMIN_EMAIL", "admin@aquacontour.local"),
        "password": password or values["ADMIN_PASSWORD"]})
    if status != 200:
        sys.exit(f"Не вдалося увійти: {status} {data}")
    return data["accessToken"]


def compose(*args, check=True):
    return subprocess.run(["docker", "compose", *args], cwd=ROOT, check=check,
                          capture_output=True, text=True)


def parse_time(text):
    """ISO 8601 з довільною кількістю знаків дробової частини секунд."""
    import re
    from datetime import datetime
    match = re.fullmatch(r"(\d{4}-\d\d-\d\dT\d\d:\d\d:\d\d)(?:\.(\d+))?(Z|[+-]\d\d:\d\d)?", text)
    date, fraction, zone = match.groups()
    return datetime.fromisoformat(f"{date}.{(fraction or '0')[:6].ljust(6, '0')}{'+00:00' if zone in (None, 'Z') else zone}")


def demo_circuit(token):
    """Контур демонстраційного об'єкта, створений bootstrap."""
    _, objects = api("GET", "/objects", token=token)
    pool = next(o for o in objects if o["name"] == "Басейн «Демо»")
    _, circuits = api("GET", f"/objects/{pool['id']}/circuits", token=token)
    return pool, circuits[0]


def wait_until(check, timeout, step=1.0):
    deadline = time.time() + timeout
    while time.time() < deadline:
        value = check()
        if value:
            return value
        time.sleep(step)
    return None
