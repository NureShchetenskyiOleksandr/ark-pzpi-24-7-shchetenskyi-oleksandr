#!/usr/bin/env python3
"""Покрокова перевірка бізнес-логіки та адміністрування для відеозапису.

Запуск: python3 demo.py          - із паузами (Enter - наступний крок)
        python3 demo.py --fast   - без пауз
"""
import json
import pathlib
import subprocess
import sys
import urllib.error
import urllib.request
import uuid
from datetime import datetime, timedelta, timezone

BASE_URL = "http://127.0.0.1:8088/api/v1"
PAUSE = "--fast" not in sys.argv


def step(title):
    """Друкує заголовок кроку та чекає на натискання Enter."""
    print(f"\n{'=' * 70}\n{title}\n{'=' * 70}")
    if PAUSE:
        input("[Enter] ")


def shorten(text, limit=400):
    """Обрізає довгий вивід, щоб на екрані лишалося головне."""
    return text if len(text) <= limit else text[:limit] + " ..."


def call(method, path, body=None, token=None, device_key=None, system_key=None):
    """Виконує запит, друкує його та відповідь, повертає тіло відповіді."""
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = f"Bearer {token}"
    if device_key:
        headers["X-Device-Key"] = device_key
    if system_key:
        headers["X-System-Key"] = system_key
    data = json.dumps(body).encode() if body is not None else None
    request = urllib.request.Request(BASE_URL + path, data, headers, method=method)

    try:
        with urllib.request.urlopen(request, timeout=10) as response:
            status, text = response.status, response.read().decode()
    except urllib.error.HTTPError as error:
        status, text = error.code, error.read().decode()
    except urllib.error.URLError as error:
        sys.exit(f"API недоступний ({error.reason}). Виконайте: docker compose up -d")

    result = json.loads(text) if text else None
    print(f"\n> {method} /api/v1{path}")
    if body is not None:
        print(shorten(json.dumps(body, ensure_ascii=False)))
    print(f"< {status}")
    if result is not None:
        printable = dict(result) if isinstance(result, dict) else result
        if isinstance(printable, dict) and "accessToken" in printable:
            printable["accessToken"] = printable["accessToken"][:25] + "..."
        print(shorten(json.dumps(printable, ensure_ascii=False, indent=2), 2000))
    return result


def query(sql):
    """Показує вміст БД напряму, в обхід API."""
    print(f"\nSQL> {sql}")
    subprocess.run(["docker", "compose", "exec", "-T", "db", "psql", "-U",
                    "aquacontour", "-d", "aquacontour", "-c", sql], check=False)


def system_key():
    """Ключ оператора платформи з локального файла .env."""
    env = pathlib.Path(__file__).with_name(".env").read_text(encoding="utf-8")
    for line in env.splitlines():
        if line.startswith("SYSTEM_ADMIN_KEY="):
            return line.split("=", 1)[1]
    sys.exit("У файлі .env немає SYSTEM_ADMIN_KEY.")


def reading(seconds_ago=0, level=60, flow=40, current=2.0):
    at = datetime.now(timezone.utc) - timedelta(seconds=seconds_ago)
    return {"messageId": str(uuid.uuid4()), "recordedAt": at.isoformat(),
            "waterLevelCm": level, "temperatureC": 24.5, "flowLpm": flow,
            "pumpCurrentA": current}


def send(key, *readings):
    call("POST", "/device/telemetry", {"readings": list(readings)}, device_key=key)


def create_circuit(token, object_id, name, suffix):
    """Контур із прив'язаним контролером."""
    circuit = call("POST", f"/objects/{object_id}/circuits",
                   {"name": name, "minWaterLevelCm": 20, "minFlowLpm": 10,
                    "maxRunMinutes": 120}, token)
    key = call("PUT", f"/circuits/{circuit['id']}/controller",
               {"serialNumber": f"ESP32-{name}-{suffix}"}, token)["deviceKey"]
    return f"/circuits/{circuit['id']}", key


def certificate_pem():
    """Тимчасовий самопідписаний сертифікат; приватний ключ не зберігається."""
    result = subprocess.run(
        ["openssl", "req", "-x509", "-newkey", "rsa:2048", "-nodes", "-days", "20",
         "-subj", "/CN=esp32-demo", "-keyout", "/dev/null", "-out", "-"],
        capture_output=True, text=True, check=True)
    return result.stdout


def main():
    sys.stdout.reconfigure(line_buffering=True)
    suffix = uuid.uuid4().hex[:6]
    admin_key = system_key()

    step("1. Підготовка: організація, фонтан, контур і контролер")
    email = f"admin-{suffix}@example.com"
    token = call("POST", "/auth/register",
                 {"organizationName": "AquaService", "email": email,
                  "password": "Passw0rd!123", "fullName": "Адмін"})["accessToken"]
    item = call("POST", "/objects", {"name": f"Фонтан «Каскад» {suffix}", "type": "Fountain",
                                     "address": "Харків", "timeZone": "Europe/Kyiv",
                                     "unitSystem": "Metric"}, token)
    circuit, key = create_circuit(token, item["id"], "Main", suffix)
    call("PUT", f"/objects/{item['id']}/instructions",
         {"instructions": "Перевіряти забірний фільтр після кожної зупинки помпи."}, token)

    step("2. Налаштування системи: перевірка меж і зміна параметрів")
    settings = call("GET", "/admin/settings", token=token)
    call("PUT", "/admin/settings", dict(settings, filterWindow=0), token)
    call("PUT", "/admin/settings", dict(settings, dryRunSeconds=10), token)

    step("3. Справна робота: медіанний фільтр і калібрування струму")
    send(key, reading(60), reading(50), reading(40, level=1), reading(30))
    print("\nПоодинокий викид рівня 1 см відфільтровано, сповіщень немає:")
    call("GET", "/alerts", token=token)
    call("POST", f"{circuit}/calibration", {}, token)

    step("4. Команда запуску та її підтвердження показами датчиків")
    command = call("POST", f"{circuit}/commands", {"mode": "Circulation"}, token)
    call("GET", "/device/commands", device_key=key)
    call("POST", f"/device/commands/{command['id']}/result", {"succeeded": True},
         device_key=key)
    send(key, reading(), reading())
    query('SELECT "Mode", "Status", "ConfirmedAt" FROM "Commands" '
          'ORDER BY "CreatedAt" DESC LIMIT 1')

    step("5. Сухий хід: сповіщення, захисна команда, заборона запуску")
    send(key, reading(flow=0), reading(-12, flow=0))
    alerts = call("GET", "/alerts?status=Open", token=token)
    dry_run = next(a for a in alerts if a["type"] == "DryRun")
    stop = call("GET", "/device/commands", device_key=key)
    call("POST", f"/device/commands/{stop[0]['id']}/result", {"succeeded": True},
         device_key=key)
    call("POST", f"{circuit}/commands", {"mode": "Circulation"}, token)

    step("6. Бізнес-процес: підтвердження, пояснення події, завдання")
    call("POST", f"/alerts/{dry_run['id']}/acknowledge", {}, token)
    draft = call("POST", f"/alerts/{dry_run['id']}/explanation", {}, token)
    print("\n" + draft["text"])
    task = call("POST", f"/alerts/{dry_run['id']}/service-task", {}, token)

    step("7. Акт робіт, чернетка звіту та її затвердження людиною")
    call("POST", f"/service-tasks/{task['id']}/report",
         {"clientRequestId": str(uuid.uuid4()), "notes": "Фільтр був забитий листям",
          "performedAt": datetime.now(timezone.utc).isoformat(),
          "checklist": [{"item": "Фільтр очищено", "isDone": True}],
          "measurements": [{"parameter": "Витрата", "value": 41, "unit": "л/хв"}]}, token)
    report = call("POST", f"/service-tasks/{task['id']}/drafts", {}, token)
    print("\n" + report["text"])
    call("POST", f"/drafts/{report['id']}/review", {"approve": True}, token)
    call("POST", f"/alerts/{dry_run['id']}/resolve", {}, token)

    step("8. Аномалія струму та захист за низького рівня")
    second, second_key = create_circuit(token, item["id"], "Jet", suffix)
    send(second_key, reading(90), reading(80), reading(70))
    call("POST", f"{second}/calibration", {}, token)
    command = call("POST", f"{second}/commands", {"mode": "Fountain"}, token)
    call("GET", "/device/commands", device_key=second_key)
    call("POST", f"/device/commands/{command['id']}/result", {"succeeded": True},
         device_key=second_key)
    send(second_key, reading(20, current=3.1), reading(10, current=3.0))
    print("\nСтрум помпи на 50 % вищий за базовий:")
    call("GET", "/alerts?status=Open", token=token)
    send(second_key, reading(2, level=6), reading(1, level=6), reading(0, level=6))
    print("\nРівень упав: сервер сам ставить у чергу вимкнення помпи:")
    call("GET", "/device/commands", device_key=second_key)

    step("9. Показники: напрацювання, кількість відмов, MTBF, агрегати")
    call("GET", f"{circuit}/analytics", token=token)
    call("GET", f"{circuit}/analytics/hourly", token=token)

    step("10. Адміністрування користувачів: блокування та пароль")
    tech = {"email": f"tech-{suffix}@example.com", "password": "Passw0rd!123"}
    user = call("POST", "/users", dict(tech, fullName="Технік", role="Technician"), token)
    tech_token = call("POST", "/auth/login", tech)["accessToken"]
    call("GET", "/admin/settings", token=tech_token)
    call("POST", f"/admin/users/{user['id']}/block", {}, token)
    call("GET", "/objects", token=tech_token)
    call("POST", f"/admin/users/{user['id']}/unblock", {}, token)
    call("PUT", f"/admin/users/{user['id']}/password", {"password": "NewPassw0rd!"}, token)
    call("POST", "/auth/login", dict(tech, password="NewPassw0rd!"))

    step("11. Ключі пристроїв і сертифікати")
    rotated = call("POST", f"{second}/controller/key", {}, token)
    call("GET", "/device/commands", device_key=second_key)
    call("GET", "/device/commands", device_key=rotated["deviceKey"])
    certificate = call("POST", "/certificates",
                       {"name": "Сертифікат контролера", "pem": certificate_pem()}, token)
    call("POST", f"/certificates/{certificate['id']}/revoke", {}, token)

    step("12. Експорт та імпорт даних і налаштувань")
    export = call("GET", "/admin/export", token=token)
    other = call("POST", "/auth/register",
                 {"organizationName": "Copy", "email": f"copy-{suffix}@example.com",
                  "password": "Passw0rd!123", "fullName": "Копія"})["accessToken"]
    call("POST", "/admin/import", export, other)
    call("GET", "/objects", token=other)

    step("13. Журнал дій, стан системи та системний журнал")
    call("GET", "/admin/audit-log?entity=Alert&pageSize=5", token=token)
    call("POST", "/system/monitoring/run", {}, system_key=admin_key)
    call("GET", "/system/status", system_key=admin_key)
    call("GET", "/system/logs?level=Warning&limit=4", system_key=admin_key)

    step("14. Резервна копія бази даних")
    subprocess.run(["docker", "compose", "exec", "-T", "backup", "sh",
                    "/scripts/backup.sh"], check=False)
    call("GET", "/system/status", system_key=admin_key)
    print("\nПеревірку завершено.")


if __name__ == "__main__":
    main()
