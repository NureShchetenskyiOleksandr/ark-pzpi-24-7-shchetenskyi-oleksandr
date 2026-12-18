#!/usr/bin/env python3
"""Початкове наповнення системи після запуску сервера (ідемпотентне).

Створює адміністратора організації, демонстраційних користувачів, об'єкт,
контур і контролер; ключ пристрою записує у /shared/device.env для IoT-клієнта.
Повторний запуск нічого не дублює.
"""
import datetime
import json
import os
import pathlib
import sys
import time
import urllib.error
import urllib.request

API = os.environ.get("API_URL", "http://api:8080") + "/api/v1"
ADMIN_EMAIL = os.environ["ADMIN_EMAIL"]
ADMIN_PASSWORD = os.environ["ADMIN_PASSWORD"]
DEMO_PASSWORD = os.environ["DEMO_PASSWORD"]
KEY_FILE = pathlib.Path("/shared/device.env")

DEMO_USERS = [
    ("operator@aquacontour.local", "Оператор Демо", "Operator"),
    ("technician@aquacontour.local", "Технік Демо", "Technician"),
    ("owner@aquacontour.local", "Власник Демо", "Owner"),
]


def call(method, path, body=None, token=None, ok=(200, 201, 204)):
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = f"Bearer {token}"
    data = json.dumps(body).encode() if body is not None else None
    request = urllib.request.Request(API + path, data, headers, method=method)
    try:
        with urllib.request.urlopen(request, timeout=15) as response:
            status, text = response.status, response.read().decode()
    except urllib.error.HTTPError as error:
        status, text = error.code, error.read().decode()
    result = json.loads(text) if text else None
    if status not in ok:
        raise RuntimeError(f"{method} {path}: {status} {text[:200]}")
    return status, result


def login_or_register():
    status, result = call("POST", "/auth/login",
                          {"email": ADMIN_EMAIL, "password": ADMIN_PASSWORD}, ok=(200, 401))
    if status == 200:
        print("адміністратор вже існує")
        return result["accessToken"]
    _, result = call("POST", "/auth/register", {
        "organizationName": "AquaService", "email": ADMIN_EMAIL,
        "password": ADMIN_PASSWORD, "fullName": "Адміністратор"})
    print("створено організацію та адміністратора")
    return result["accessToken"]


def main():
    token = login_or_register()

    existing = {user["email"] for _, users in [call("GET", "/users", token=token)] for user in users}
    for email, name, role in DEMO_USERS:
        if email not in existing:
            call("POST", "/users", {"email": email, "password": DEMO_PASSWORD,
                                    "fullName": name, "role": role, "language": "uk"}, token)
            print(f"створено користувача {email} ({role})")

    _, objects = call("GET", "/objects", token=token)
    pool = next((item for item in objects if item["name"] == "Басейн «Демо»"), None)
    if pool is None:
        _, pool = call("POST", "/objects", {
            "name": "Басейн «Демо»", "type": "Pool", "address": "Харків, вул. Наукова, 1",
            "timeZone": "Europe/Kyiv", "unitSystem": "Metric"}, token)
        print("створено об'єкт")

    _, tasks = call("GET", "/service-tasks", token=token)
    if not any(task["waterObjectId"] == pool["id"] for task in tasks):
        _, users = call("GET", "/users", token=token)
        technician = next(user for user in users if user["role"] == "Technician")
        due = (datetime.date.today() + datetime.timedelta(days=1)).isoformat()
        call("POST", "/service-tasks", {
            "waterObjectId": pool["id"], "title": "Огляд забірного отвору та фільтра",
            "dueDate": due, "assigneeId": technician["id"], "status": "Planned"}, token)
        print("створено сервісне завдання для техніка")

    _, circuits = call("GET", f"/objects/{pool['id']}/circuits", token=token)
    circuit = circuits[0] if circuits else None
    if circuit is None:
        _, circuit = call("POST", f"/objects/{pool['id']}/circuits", {
            "name": "Основний контур", "minWaterLevelCm": 20,
            "minFlowLpm": 10, "maxRunMinutes": 240}, token)
        print("створено контур")

    if circuit.get("controllerSerialNumber") is None:
        _, controller = call("PUT", f"/circuits/{circuit['id']}/controller",
                             {"serialNumber": "ESP32-DOCKER-1"}, token)
    elif not KEY_FILE.exists():
        _, controller = call("POST", f"/circuits/{circuit['id']}/controller/key", {}, token)
    else:
        KEY_FILE.chmod(0o644)
        print("ключ пристрою вже видано")
        return
    KEY_FILE.write_text(f"DEVICE_KEY={controller['deviceKey']}\n", encoding="utf-8")
    KEY_FILE.chmod(0o644)  # том доступний лише контейнерам bootstrap та iot
    print("ключ пристрою записано для IoT-клієнта")


if __name__ == "__main__":
    for attempt in range(30):
        try:
            main()
            sys.exit(0)
        except (RuntimeError, urllib.error.URLError, ConnectionError) as error:
            print(f"спроба {attempt + 1}: {error}", flush=True)
            time.sleep(3)
    sys.exit("bootstrap не вдався")
