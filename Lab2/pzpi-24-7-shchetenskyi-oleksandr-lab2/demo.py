#!/usr/bin/env python3
"""Покрокова перевірка API для відеозапису.

Запуск: python3 demo.py          - із паузами (Enter - наступний крок)
        python3 demo.py --fast   - без пауз
"""
import json
import subprocess
import sys
import urllib.error
import urllib.request
import uuid
from datetime import datetime, timezone

BASE_URL = "http://127.0.0.1:8088/api/v1"
PAUSE = "--fast" not in sys.argv


def step(title):
    """Друкує заголовок кроку та чекає на натискання Enter."""
    print(f"\n{'=' * 70}\n{title}\n{'=' * 70}")
    if PAUSE:
        input("[Enter] ")


def call(method, path, body=None, token=None, device_key=None):
    """Виконує запит, друкує його та відповідь, повертає тіло відповіді."""
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = f"Bearer {token}"
    if device_key:
        headers["X-Device-Key"] = device_key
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
        print(json.dumps(body, ensure_ascii=False))
    print(f"< {status}")
    if result is not None:
        printable = dict(result) if isinstance(result, dict) else result
        if isinstance(printable, dict) and "accessToken" in printable:
            printable["accessToken"] = printable["accessToken"][:25] + "..."
        print(json.dumps(printable, ensure_ascii=False, indent=2))
    return result


def query(sql):
    """Показує вміст БД напряму, в обхід API."""
    print(f"\nSQL> {sql}")
    subprocess.run(["docker", "compose", "exec", "-T", "db", "psql", "-U",
                    "aquacontour", "-d", "aquacontour", "-c", sql], check=False)


def now():
    return datetime.now(timezone.utc).isoformat()


def reading(level, flow):
    return {"messageId": str(uuid.uuid4()), "recordedAt": now(), "waterLevelCm": level,
            "temperatureC": 24.5, "flowLpm": flow, "pumpCurrentA": 2.1}


def main():
    suffix = uuid.uuid4().hex[:6]

    step("1. Реєстрація організації та адміністратора")
    email = f"admin-{suffix}@example.com"
    call("POST", "/auth/register", {"organizationName": "AquaService", "email": email,
                                    "password": "Passw0rd!123", "fullName": "Адмін"})
    token = call("POST", "/auth/login",
                 {"email": email, "password": "Passw0rd!123"})["accessToken"]

    step("2. Запит без токена відхиляється")
    call("GET", "/objects")

    step("3. Користувачі та ролі")
    call("POST", "/users", {"email": f"tech-{suffix}@example.com", "password": "Passw0rd!123",
                            "fullName": "Технік", "role": "Technician"}, token)

    step("4. CRUD: водний об'єкт і контур")
    item = call("POST", "/objects", {"name": "Фонтан на площі", "type": "Fountain",
                                     "address": "Харків", "timeZone": "Europe/Kyiv",
                                     "unitSystem": "Metric"}, token)
    call("PUT", f"/objects/{item['id']}", {"name": "Фонтан «Каскад»", "type": "Fountain",
                                           "address": "Харків", "timeZone": "Europe/Kyiv",
                                           "unitSystem": "Metric"}, token)
    circuit = call("POST", f"/objects/{item['id']}/circuits",
                   {"name": "Головний", "minWaterLevelCm": 20, "minFlowLpm": 10,
                    "maxRunMinutes": 120}, token)
    circuit_url = f"/circuits/{circuit['id']}"

    step("5. Прив'язування контролера та розклад")
    key = call("PUT", f"{circuit_url}/controller",
               {"serialNumber": f"ESP32-{suffix}"}, token)["deviceKey"]
    call("POST", f"{circuit_url}/schedules", {"dayOfWeek": "Monday", "startTime": "08:00:00",
                                              "durationMinutes": 60, "mode": "Circulation"},
         token)

    step("6. IoT-клієнт надсилає телеметрію; повтор пакета не дублюється")
    batch = {"readings": [reading(65, 0), reading(64.8, 0)]}
    call("POST", "/device/telemetry", batch, device_key=key)
    call("POST", "/device/telemetry", batch, device_key=key)
    call("GET", f"{circuit_url}/telemetry", token=token)

    step("7. Команда: черга -> прийнята -> виконана")
    command = call("POST", f"{circuit_url}/commands", {"mode": "Fountain"}, token)
    call("POST", f"{circuit_url}/commands", {"mode": "Circulation"}, token)
    call("GET", "/device/commands", device_key=key)
    call("POST", f"/device/commands/{command['id']}/result", {"succeeded": True},
         device_key=key)
    call("GET", circuit_url, token=token)

    step("8. Блокування: низький рівень води")
    call("POST", "/device/telemetry", {"readings": [reading(8, 0)]}, device_key=key)
    call("POST", f"{circuit_url}/commands", {"mode": "Circulation"}, token)

    step("9. Сервісне завдання та офлайн-акт (надісланий двічі)")
    task = call("POST", "/service-tasks", {"waterObjectId": item["id"],
                                           "title": "Очистити фільтр",
                                           "dueDate": "2026-12-20"}, token)
    report = {"clientRequestId": str(uuid.uuid4()), "notes": "Виконано", "performedAt": now(),
              "checklist": [{"item": "Фільтр очищено", "isDone": True}],
              "measurements": [{"parameter": "pH", "value": 7.3, "unit": "pH"}]}
    call("POST", f"/service-tasks/{task['id']}/report", report, token)
    call("POST", f"/service-tasks/{task['id']}/report", report, token)

    step("10. Статистика та журнал дій")
    call("GET", f"/objects/{item['id']}/statistics", token=token)
    call("GET", "/audit-log", token=token)

    step("11. Перевірка даних безпосередньо в PostgreSQL")
    query('SELECT "Name", "Type", "TimeZone" FROM "WaterObjects" '
          'ORDER BY "Name" LIMIT 5')
    query('SELECT "Mode", "Status", "FailureReason" FROM "Commands" '
          'ORDER BY "CreatedAt" DESC LIMIT 3')
    query('SELECT "Email", "Role", left("PasswordHash", 20) AS hash FROM "Users" '
          f"WHERE \"Email\" LIKE '%{suffix}%'")
    print("\nПеревірку завершено.")


if __name__ == "__main__":
    main()
