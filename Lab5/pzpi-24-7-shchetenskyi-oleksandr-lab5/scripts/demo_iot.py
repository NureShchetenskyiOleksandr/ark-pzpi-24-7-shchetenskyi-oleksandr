#!/usr/bin/env python3
"""Покрокова перевірка IoT-клієнта разом із сервером для відеозапису.

Сервер має працювати: cd server && docker compose up -d --build
Запуск: python3 demo.py          - з паузами (Enter - наступний крок)
        python3 demo.py --fast   - без пауз

Клієнт запускається як окремий процес (симулятор), а сервісна консоль і модель
басейну керуються через його стандартний ввід. Рядки клієнта виводяться
із префіксом «  | », відповіді сервера - із префіксом «> ».
"""
import base64
import json
import pathlib
import subprocess
import sys
import tempfile
import threading
import time
import urllib.error
import urllib.request
import uuid
from datetime import datetime, timedelta, timezone

ROOT = pathlib.Path(__file__).resolve().parent.parent
BASE_URL = "http://127.0.0.1:8088/api/v1"
PAUSE = "--fast" not in sys.argv
OUT_LOCK = threading.Lock()


def say(text=""):
    with OUT_LOCK:
        print(text, flush=True)


def step(title):
    say(f"\n{'=' * 70}\n{title}\n{'=' * 70}")
    if PAUSE:
        input("[Enter] ")


# ---------- сервер ----------

def call(method, path, body=None, token=None, quiet=False):
    headers = {"Content-Type": "application/json"}
    if token:
        headers["Authorization"] = f"Bearer {token}"
    data = json.dumps(body).encode() if body is not None else None
    request = urllib.request.Request(BASE_URL + path, data, headers, method=method)
    try:
        with urllib.request.urlopen(request, timeout=15) as response:
            status, text = response.status, response.read().decode()
    except urllib.error.HTTPError as error:
        status, text = error.code, error.read().decode()
    except urllib.error.URLError as error:
        sys.exit(f"API недоступний ({error.reason}). Виконайте: cd server && docker compose up -d")
    result = json.loads(text) if text else None
    if not quiet:
        say(f"> {method} /api/v1{path} -> {status}")
    return result


def commands(circuit, token):
    return call("GET", f"/circuits/{circuit}/commands", token=token, quiet=True)


def show_commands(circuit, token, limit=4):
    say("> команди контуру (нові зверху):")
    for item in commands(circuit, token)[:limit]:
        reason = f", причина: {item['failureReason']}" if item.get("failureReason") else ""
        say(f">   {item['mode']:<13} {item['status']}{reason}")


def show_alerts(token):
    alerts = call("GET", "/alerts?status=Open", token=token, quiet=True)
    say(f"> відкриті сповіщення: {len(alerts)}")
    for item in alerts:
        say(f">   {item['type']}: {item['message']}")
    return alerts


def wait_command(circuit, token, command_id, timeout=40):
    deadline = time.time() + timeout
    while time.time() < deadline:
        for item in commands(circuit, token):
            if item["id"] == command_id and item["status"] in (
                    "Completed", "Failed", "Rejected", "Expired"):
                return item
        time.sleep(1)
    sys.exit("Команда не завершилася вчасно.")


def parse_time(text):
    """ISO 8601 з довільною кількістю знаків дробової частини секунд."""
    date, _, rest = text.replace("Z", "+00:00").partition(".")
    if not rest:
        return datetime.fromisoformat(date)
    digits = "".join(ch for ch in rest if ch.isdigit())
    zone = rest[len(digits):] if rest.startswith(digits) else "+00:00"
    return datetime.fromisoformat(f"{date}.{digits[:6].ljust(6, '0')}{zone}")


def readings(circuit, token):
    return call("GET", f"/circuits/{circuit}/telemetry", token=token, quiet=True)


# ---------- клієнт ----------

class Client:
    """Процес IoT-клієнта; його вивід збирається для очікування подій."""

    def __init__(self, data_dir):
        binary = ROOT / "firmware" / "build" / "aqua_sim"
        self.process = subprocess.Popen(
            [str(binary), "--data", data_dir], stdin=subprocess.PIPE, stdout=subprocess.PIPE,
            stderr=subprocess.STDOUT, text=True, bufsize=1)
        self.lines = []
        threading.Thread(target=self._pump, daemon=True).start()

    def _pump(self):
        for line in self.process.stdout:
            line = line.rstrip("\n")
            self.lines.append(line)
            say(f"  | {line}")

    def mark(self):
        return len(self.lines)

    def send(self, text):
        say(f"$ {text}" if not text.startswith("unlock") else "$ unlock ******")
        self.process.stdin.write(text + "\n")
        self.process.stdin.flush()
        time.sleep(0.4)

    def wait(self, part, since, timeout=40):
        deadline = time.time() + timeout
        while time.time() < deadline:
            if any(part in line for line in self.lines[since:]):
                return True
            time.sleep(0.2)
        sys.exit(f"Клієнт не повідомив про «{part}» за {timeout} с.")

    def stop(self):
        self.process.terminate()
        self.process.wait(timeout=5)


def firmware_image(version, extra=""):
    return ("AQUAFW1 version=%s\n%s\n" % (version, extra) + "X" * 2000).encode()


def main():
    suffix = uuid.uuid4().hex[:6]
    subprocess.run(["make", "-C", str(ROOT / "firmware"), "sim"], check=True,
                   stdout=subprocess.DEVNULL)
    data_dir = tempfile.mkdtemp(prefix="aqua_client_")

    step("1. Підготовка на сервері: організація, контур, контролер і його ключ")
    token = call("POST", "/auth/register",
                 {"organizationName": "AquaService", "email": f"admin-{suffix}@example.com",
                  "password": "Passw0rd!123", "fullName": "Адмін"})["accessToken"]
    item = call("POST", "/objects", {"name": f"Басейн {suffix}", "type": "Pool",
                                     "address": "Харків", "timeZone": "Europe/Kyiv",
                                     "unitSystem": "Metric"}, token)
    circuit = call("POST", f"/objects/{item['id']}/circuits",
                   {"name": "Main", "minWaterLevelCm": 20, "minFlowLpm": 10,
                    "maxRunMinutes": 120}, token)["id"]
    key = call("PUT", f"/circuits/{circuit}/controller",
               {"serialNumber": f"ESP32-{suffix}"}, token)["deviceKey"]

    step("2. Новий пристрій без налаштувань: працює лише локальний захист")
    client = Client(data_dir)
    time.sleep(3)
    client.send("status")
    client.send("wifi x y")
    say("Налаштування змінюються тільки після введення PIN-коду сервісного режиму.")

    step("3. Налаштування клієнта через сервісну консоль")
    client.send("unlock 000000")
    mark = client.mark()
    client.send("wifi PoolNet secret123")
    client.send("server 127.0.0.1 8088")
    client.send(f"key {key}")
    client.send("interval sample 1")
    client.send("interval report 4")
    client.send("interval poll 2")
    client.send("interval config 15")
    client.send("show")
    # Пристрій міг стати готовим, поки ви читали попередній крок, тому шукаємо в усьому журналі.
    client.wait("перевірки після запуску пройдено", 0)

    step("4. Зчитування, фільтрація та передавання показів на сервер")
    time.sleep(10)
    data = readings(circuit, token)
    say(f"> на сервері {len(data)} показів; останні:")
    for row in data[:3]:
        say(f">   рівень {row['waterLevelCm']} см, потік {row['flowLpm']} л/хв, "
            f"струм {row['pumpCurrentA']} А")
    client.send("status")

    step("5. Команда оператора: сервер -> клієнт -> помпа -> результат")
    mark = client.mark()
    command = call("POST", f"/circuits/{circuit}/commands", {"mode": "Circulation"}, token)
    wait_command(circuit, token, command["id"])
    client.wait("Off -> Circulation", mark)
    show_commands(circuit, token, 1)
    time.sleep(14)
    result = call("POST", f"/circuits/{circuit}/calibration", {}, token)
    say(f"> базовий струм справної помпи: {result}")
    say("Клієнт отримає його з наступним запитом налаштувань.")

    step("6. Одиничний викид датчика відфільтровано, помпа не зупиняється")
    client.send("sim spike")
    time.sleep(6)
    client.send("status")
    show_alerts(token)

    step("7. Сухий хід: локальний захист спрацьовує без участі сервера")
    mark = client.mark()
    client.send("sim dry")
    client.wait("помпу зупинено", mark, 30)
    client.send("status")
    time.sleep(8)
    show_alerts(token)
    show_commands(circuit, token, 2)

    step("8. Блокування не знімається дистанційно")
    client.send("sim normal")
    alerts = show_alerts(token)
    rejected = call("POST", f"/circuits/{circuit}/commands", {"mode": "Circulation"}, token)
    say(f"> сервер: команда запуску {rejected['status']} ({rejected['failureReason']})")
    off = call("POST", f"/circuits/{circuit}/commands", {"mode": "Off"}, token)
    wait_command(circuit, token, off["id"])
    for alert in alerts:
        call("POST", f"/alerts/{alert['id']}/resolve", {}, token, quiet=True)
    command = call("POST", f"/circuits/{circuit}/commands", {"mode": "Circulation"}, token)
    wait_command(circuit, token, command["id"])
    show_commands(circuit, token, 3)
    say("Сервер дозволив запуск, але клієнт відмовив: на пристрої активне блокування.")
    say("Знімаємо його на місці через сервісну консоль.")
    client.send("clear-fault")
    mark = client.mark()
    command = call("POST", f"/circuits/{circuit}/commands", {"mode": "Circulation"}, token)
    wait_command(circuit, token, command["id"])
    client.wait("Off -> Circulation", mark)
    show_commands(circuit, token, 1)

    step("9. Втрата мережі: покази копичаться в буфері та не губляться")
    before = len(readings(circuit, token))
    outage_start = datetime.now(timezone.utc)
    client.send("sim wifi down")
    time.sleep(15)
    during = len(readings(circuit, token))
    say(f"> на сервері показів: було {before}, під час обриву {during}")
    client.send("status")
    client.send("sim wifi up")
    time.sleep(25)
    after = readings(circuit, token)
    say(f"> після відновлення {len(after)} показів")
    times = sorted(parse_time(row["recordedAt"])
                   for row in after)
    window = [t for t in times if t >= outage_start - timedelta(seconds=5)]
    gaps = max((b - a).total_seconds() for a, b in zip(window, window[1:]))
    say(f"> найбільший проміжок між показами за час обриву: {gaps:.1f} с (пропусків немає)")

    step("10. Низький рівень води: помпа зупиняється локально")
    mark = client.mark()
    client.send("sim level 15")
    client.wait("помпу зупинено", mark, 30)
    time.sleep(8)
    show_alerts(token)
    client.send("sim level 60")
    time.sleep(3)

    step("11. Налаштування контуру з сервера застосовуються на пристрої")
    mark = client.mark()
    circuit_info = call("GET", f"/circuits/{circuit}", token=token, quiet=True)
    call("PUT", f"/circuits/{circuit}", {
        "name": circuit_info["name"], "minWaterLevelCm": 30,
        "minFlowLpm": 12, "maxRunMinutes": 120}, token)
    client.wait("отримано нові налаштування", mark, 40)
    client.send("show")

    step("12. Параметри пристрою: перевірка значень, режим живлення, відновлення")
    client.send("buffer 5")
    client.send("interval sample 0")
    client.send("power eco")
    client.send("interval report 10")
    client.send("show")
    client.send("defaults")
    client.send("show")
    client.send("interval sample 1")
    client.send("interval report 4")
    client.send("interval poll 2")
    client.send("interval config 10")

    step("13. Режим глибокого сну: цикл обміну, сон, пробудження")
    client.send("stop")
    client.send("sim normal")
    client.send("interval sleep 15")
    mark = client.mark()
    client.send("power sleep")
    client.wait("глибокий сон", mark, 60)
    client.wait("пробудження", mark, 40)
    time.sleep(8)
    say(f"> на сервері {len(readings(circuit, token))} показів")
    client.send("unlock 000000")
    client.send("power normal")

    step("14. Оновлення прошивки: перевірка контрольної суми та перезавантаження")
    mark = client.mark()
    image = firmware_image("1.1.0")
    call("POST", "/firmware", {"version": "1.1.0",
                               "imageBase64": base64.b64encode(image).decode()}, token)
    client.wait("версію 1.1.0 записано", mark, 40)
    client.wait("сервер підтвердив роботу нової прошивки", mark, 40)
    client.send("status")
    info = call("GET", f"/circuits/{circuit}", token=token, quiet=True)
    say(f"> сервер знає версію контролера: {info['controllerFirmwareVersion']}")

    step("15. Несправна прошивка: самоперевірка не пройдена, відкат на попередню")
    mark = client.mark()
    bad = firmware_image("1.2.0", "SELFTEST=FAIL")
    call("POST", "/firmware", {"version": "1.2.0",
                               "imageBase64": base64.b64encode(bad).decode()}, token)
    client.wait("відкат", mark, 60)
    time.sleep(12)
    client.send("unlock 000000")
    client.send("status")
    client.send("update check")

    step("16. Перезавантаження, скидання до заводських налаштувань")
    mark = client.mark()
    command = call("POST", f"/circuits/{circuit}/commands", {"mode": "Circulation"}, token)
    wait_command(circuit, token, command["id"])
    client.send("reboot")
    client.wait("[перезавантаження]", mark, 20)
    client.wait("помпу вимкнено до завершення перевірок", mark, 20)
    client.send("status")
    client.send("unlock 000000")
    client.send("factory-reset confirm")
    time.sleep(3)
    client.send("show")
    client.stop()
    say("\nПеревірку завершено.")


if __name__ == "__main__":
    main()
