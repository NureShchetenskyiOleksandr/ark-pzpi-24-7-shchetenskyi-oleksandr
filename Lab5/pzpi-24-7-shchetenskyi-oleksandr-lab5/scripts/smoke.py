#!/usr/bin/env python3
"""Перевірка розгорнутої системи: контейнери, БД, API, вебклієнт, IoT-клієнт, наскрізний сценарій.

Запуск після `docker compose up -d --build`:  python3 scripts/smoke.py
Код виходу 0 - усі перевірки пройдено.
"""
import json
import sys
import time

from common import (HTTP_REDIRECT, WEB, api, compose, demo_circuit, env, login, parse_time,
                    request, wait_until)

results = []


def check(name, condition, detail=""):
    results.append((name, bool(condition), detail))
    print(f"[{'ПРОЙДЕНО' if condition else 'ПОМИЛКА '}] {name}" + (f" - {detail}" if detail else ""), flush=True)
    return bool(condition)


def containers():
    output = compose("ps", "--all", "--format", "json").stdout
    items = [json.loads(line) for line in output.splitlines() if line.strip()]
    return {item["Service"]: item for item in items}


def main():
    values = env()

    print("\n== 1. Контейнери ==")
    state = containers()
    for service in ("db", "api", "web", "iot", "backup"):
        item = state.get(service, {})
        healthy = item.get("State") == "running" and item.get("Health", "") in ("", "healthy")
        check(f"контейнер {service} працює", healthy, f"{item.get('State')}/{item.get('Health') or 'без перевірки'}")
    boot = state.get("bootstrap", {})
    check("bootstrap завершився успішно", boot.get("State") == "exited" and boot.get("ExitCode") == 0)

    print("\n== 2. База даних і API ==")
    status, _, text = request("GET", f"{WEB}/health")
    check("GET /health через проксі", status == 200 and '"database":"up"' in text, text.strip())
    count = compose("exec", "-T", "db", "psql", "-U", "aquacontour", "-d", "aquacontour", "-tAc",
                    'SELECT count(*) FROM "Controllers"', check=False).stdout.strip()
    check("БД доступна напряму, є контролер", count.isdigit() and int(count) >= 1, f"контролерів: {count}")
    status, _, text = request("GET", f"{WEB}/swagger/v1/swagger.json")
    operations = sum(1 for p in json.loads(text)["paths"].values() for m in p if m in ("get", "post", "put", "delete", "patch")) if status == 200 else 0
    check("специфікація OpenAPI", operations >= 70, f"операцій: {operations}")
    check("API без токена відхиляє запит", api("GET", "/objects")[0] == 401)
    check("хибний пароль відхилено", api("POST", "/auth/login", {"email": values["ADMIN_EMAIL"], "password": "wrong-password"})[0] == 401)
    token = login()
    operator = login("operator@aquacontour.local", values["DEMO_PASSWORD"])
    status, objects = api("GET", "/objects", token=token)
    check("вхід адміністратора та список об'єктів", status == 200 and len(objects) >= 1)
    pool, circuit = demo_circuit(token)
    check("демонстраційний контур має контролер", circuit.get("controllerSerialNumber") == "ESP32-DOCKER-1")

    print("\n== 3. Вебклієнт і мережа ==")
    status, headers, text = request("GET", f"{WEB}/")
    check("головна сторінка", status == 200 and "AquaContour" in text)
    lower = {k.lower(): v for k, v in headers.items()}
    check("заголовки безпеки", all(k in lower for k in ("content-security-policy", "strict-transport-security", "x-content-type-options", "x-frame-options")))
    for path in ("/app.js", "/api.js", "/m.html", "/m.js", "/sw.js", "/manifest.webmanifest", "/style.css"):
        check(f"статичний файл {path}", request("GET", WEB + path)[0] == 200)
    status, headers, _ = request("GET", HTTP_REDIRECT + "/", follow=False)
    check("HTTP перенаправляє на HTTPS", status == 301 and headers.get("Location", "").startswith("https://"))

    print("\n== 4. IoT-клієнт і взаємодія із сервером ==")
    def readings():
        return api("GET", f"/circuits/{circuit['id']}/telemetry", token=token)[1]
    first = readings()
    check("покази надходять від IoT-клієнта", len(first) > 0, f"показів: {len(first)}")
    time.sleep(12)
    second = readings()
    check("кількість показів зростає", len(second) > len(first), f"{len(first)} -> {len(second)}")
    age = (time.time() - parse_time(second[0]["recordedAt"]).timestamp()) if second else 999
    check("останній показ свіжий", age < 20, f"{age:.0f} с тому")
    _, info = api("GET", f"/circuits/{circuit['id']}", token=token)
    check("сервер знає версію прошивки пристрою", bool(info.get("controllerFirmwareVersion")), str(info.get("controllerFirmwareVersion")))

    print("\n== 5. Наскрізний сценарій: команда оператора ==")
    status, command = api("POST", f"/circuits/{circuit['id']}/commands", {"mode": "Circulation"}, token)
    check("команду прийнято сервером", status == 201 and command["status"] in ("Queued", "Rejected"), command.get("status"))
    done = wait_until(lambda: next((c for c in api("GET", f"/circuits/{circuit['id']}/commands", token=token)[1]
                                    if c["id"] == command["id"] and c["status"] in ("Completed", "Failed", "Rejected")), None), 30)
    check("IoT-клієнт виконав команду", done and done["status"] == "Completed", done and done["status"])
    api("POST", f"/circuits/{circuit['id']}/commands", {"mode": "Off"}, token)

    print("\n== 6. Адміністрування ==")
    check("список користувачів", len(api("GET", "/users", token=token)[1]) >= 4)
    check("налаштування організації", api("GET", "/admin/settings", token=token)[0] == 200)
    audit = api("GET", "/admin/audit-log?pageSize=5", token=token)[1]
    check("журнал дій", audit["total"] > 0, f"записів: {audit['total']}")
    check("стан системи без ключа відхилено", api("GET", "/system/status")[0] == 401)
    status, _, text = request("GET", f"{WEB}/api/v1/system/status", headers={"X-System-Key": values["SYSTEM_ADMIN_KEY"]})
    check("стан системи з ключем оператора", status == 200)
    check("оператор не має доступу до адміністрування", api("GET", "/admin/settings", token=operator)[0] == 403)

    print("\n== 7. Захист від підбору пароля ==")
    codes = [api("POST", "/auth/login", {"email": "x@example.com", "password": "bad"})[0] for _ in range(25)]
    check("обмеження частоти спроб входу", 429 in codes, f"коди: {sorted(set(codes))}")

    failed = [r for r in results if not r[1]]
    print(f"\nПідсумок: пройдено {len(results) - len(failed)} з {len(results)}")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
