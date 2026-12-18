#!/usr/bin/env python3
"""Перевірка стійкості розгорнутої системи до збоїв окремих компонентів.

Для кожного сценарію вимірюється втрата показів на сервері: IoT-клієнт вимірює
кожні 2 секунди, тож очікувана кількість записів за вікно відома.
Запуск: python3 scripts/resilience.py [A B C D E]   (без аргументів - усі сценарії)
"""
import sys
import time
from datetime import datetime, timedelta, timezone

from common import api, compose, demo_circuit, login, parse_time, request, wait_until, WEB

SAMPLE_S = 2.0
results = []


def now():
    return datetime.now(timezone.utc)


def wait_api(timeout=120):
    return wait_until(lambda: request("GET", f"{WEB}/health", timeout=3)[0] == 200, timeout, 2)


def stats(token, circuit_id, start, end):
    """Кількість показів, найбільший проміжок і частка втрат у вікні [start, end].

    Пропущеними вважаються вибірки, яких бракує в проміжках між сусідніми записами:
    проміжок g секунд означає round(g / 2) - 1 пропущених вимірів.
    """
    data = api("GET", f"/circuits/{circuit_id}/telemetry", token=token)[1]
    times = sorted(parse_time(r["recordedAt"]) for r in data)
    window = [t for t in times if start <= t <= end]
    if len(window) < 2:
        return 0, 0.0, 100.0
    gaps = [(b - a).total_seconds() for a, b in zip(window, window[1:])]
    missing = sum(max(0, round(g / SAMPLE_S) - 1) for g in gaps)
    return len(window), max(gaps), missing / (len(window) + missing) * 100


def record(name, ok, detail):
    results.append((name, ok, detail))
    print(f"[{'ПРОЙДЕНО' if ok else 'ПОМИЛКА '}] {name} - {detail}", flush=True)


def scenario_a(token, circuit):
    print("\n== A. Сервер недоступний 45 секунд ==", flush=True)
    start = now()
    compose("stop", "api")
    time.sleep(45)
    compose("start", "api")
    wait_api()
    time.sleep(45)   # час на надсилання буфера
    count, gap, lost = stats(token, circuit["id"], start, now() - timedelta(seconds=15))
    record("A. Втрата показів після відновлення сервера", lost <= 1.0, f"показів {count}, втрати {lost:.2f} %, найбільший проміжок {gap:.1f} с")


def scenario_b(token, circuit):
    print("\n== B. Перезапуск бази даних ==", flush=True)
    start = now()
    compose("restart", "db")
    wait_api()
    time.sleep(60)
    count, gap, lost = stats(token, circuit["id"], start, now() - timedelta(seconds=15))
    record("B. Втрата показів після перезапуску БД", lost <= 1.0, f"показів {count}, втрати {lost:.2f} %, найбільший проміжок {gap:.1f} с")


def scenario_c(token, circuit):
    print("\n== C. Перезапуск IoT-клієнта ==", flush=True)
    start = now()
    compose("restart", "iot")
    time.sleep(40)
    # Вікно починається трохи раніше: проміжок, спричинений самим перезапуском, теж має бути видно.
    count, gap, lost = stats(token, circuit["id"], start - timedelta(seconds=5), now() - timedelta(seconds=10))
    command = api("POST", f"/circuits/{circuit['id']}/commands", {"mode": "Circulation"}, token)[1]
    done = wait_until(lambda: next((c for c in api("GET", f"/circuits/{circuit['id']}/commands", token=token)[1]
                                    if c["id"] == command["id"] and c["status"] in ("Completed", "Failed", "Rejected")), None), 30)
    api("POST", f"/circuits/{circuit['id']}/commands", {"mode": "Off"}, token)
    record("C. Дані та команди після перезапуску клієнта", bool(done) and done["status"] == "Completed" and gap < 25,
           f"перерва в даних {gap:.1f} с (зупинка, запуск і перевірки клієнта), втрати у вікні {lost:.1f} %, команда {done and done['status']}")


def scenario_d(token, circuit):
    print("\n== D. Резервна копія бази даних ==", flush=True)
    out = compose("exec", "-T", "backup", "sh", "/scripts/backup.sh", check=False)
    files = compose("exec", "-T", "backup", "sh", "-c", "ls -l /backups | tail -n 3", check=False).stdout
    print(files.strip())
    newest = compose("exec", "-T", "backup", "sh", "-c",
                     "f=$(ls -t /backups/* | head -n 1); pg_restore -l \"$f\" >/dev/null 2>&1 && echo valid || (gzip -t \"$f\" 2>/dev/null && echo valid); stat -c %s \"$f\"",
                     check=False).stdout.split()
    record("D. Резервна копія створюється й читається", out.returncode == 0 and "valid" in newest and int(newest[-1]) > 1000,
           f"розмір {newest[-1] if newest else '?'} байт")


def scenario_e(token, circuit):
    print("\n== E. Повний перезапуск стенда без втрати даних ==", flush=True)
    before = len(api("GET", f"/circuits/{circuit['id']}/telemetry", token=token)[1])
    compose("down")
    compose("up", "-d")
    wait_api(180)
    time.sleep(40)
    fresh = login()
    _, circuit2 = demo_circuit(fresh)
    after = api("GET", f"/circuits/{circuit['id']}/telemetry", token=fresh)[1]
    newest_age = (now() - parse_time(after[0]["recordedAt"])).total_seconds() if after else 999
    record("E. Дані збережені, клієнт продовжив роботу", circuit2["id"] == circuit["id"] and len(after) >= before and newest_age < 20,
           f"показів було {before}, стало {len(after)}, найновіший {newest_age:.0f} с тому")


SCENARIOS = {"A": scenario_a, "B": scenario_b, "C": scenario_c, "D": scenario_d, "E": scenario_e}


def main():
    chosen = [a.upper() for a in sys.argv[1:]] or list(SCENARIOS)
    token = login()
    _, circuit = demo_circuit(token)
    for key in chosen:
        SCENARIOS[key](token, circuit)
        token = login()     # токен міг прострочитися; частота входу нижча за ліміт проксі
    failed = [r for r in results if not r[1]]
    print(f"\nПідсумок: пройдено {len(results) - len(failed)} з {len(results)}")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
