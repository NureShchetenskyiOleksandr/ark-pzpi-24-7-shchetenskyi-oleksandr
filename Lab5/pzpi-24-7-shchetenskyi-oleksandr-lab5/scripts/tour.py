#!/usr/bin/env python3
"""Покрокова демонстрація розгорнутої системи для відеозапису.

Сценарій керує IoT-клієнтом у контейнері через сервісну консоль, а що показати
у вебклієнті, виводить підказками. Enter - наступний крок.
Запуск: python3 scripts/tour.py [--fast]
"""
import subprocess
import sys
import time

from common import ROOT, WEB, compose, env

PAUSE = "--fast" not in sys.argv
PIN = "000000"


def step(title, hint=""):
    print(f"\n{'=' * 72}\n{title}\n{'=' * 72}", flush=True)
    if hint:
        print(f"[ПОКАЖІТЬ] {hint}", flush=True)
    if PAUSE:
        input("[Enter] ")


def iot(command, wait=1.5):
    """Рядок у консоль IoT-клієнта та вивід клієнта за цей час."""
    print(f"$ {'unlock ******' if command.startswith('unlock') else command}", flush=True)
    compose("exec", "-T", "iot", "sh", "-c", f"echo '{command}' > /run/iot/console")
    time.sleep(wait)
    out = compose("logs", "--no-log-prefix", "--since", f"{int(wait) + 2}s", "iot").stdout
    for line in out.splitlines():
        print(f"  | {line}")


def main():
    values = env()
    step("1. Запуск системи",
         "термінал: docker compose ps (усі контейнери healthy), потім цей сценарій")
    print(compose("ps", "--format", "table {{.Service}}\t{{.Status}}\t{{.Ports}}").stdout)
    print(f"Вебклієнт: {WEB}   (адміністратор: {values['ADMIN_EMAIL']}, пароль у файлі .env)")
    print(f"Swagger: {WEB}/swagger   Прямий доступ до API: http://127.0.0.1:8088")
    subprocess.run([sys.executable, str(ROOT / "scripts" / "smoke.py")], check=False)

    step("2. Бізнес-логіка: об'єкт, стан і графіки",
         "вебклієнт: Об'єкти -> Басейн «Демо»: стан, графіки рівня, витрати та струму")
    print("Клієнт IoT надсилає покази кожні 5 секунд; графіки оновлюються автоматично.")

    step("3. Бізнес-логіка: команда оператора",
         "кнопка «Циркуляція»: команда стає в чергу, клієнт її виконує, на графіку витрати з'являється потік")
    iot("status", 1)

    step("4. Бізнес-логіка: сухий хід, захист і сповіщення",
         "вкладка «Сповіщення»: після виконання кроку з'явиться DryRun; кнопки «Підтвердити», «Пояснення», «Завдання»")
    iot("sim dry", 1)
    print("Чекаємо ~25 с: клієнт зупинить помпу, сервер створить сповіщення...")
    time.sleep(25)
    iot("status", 1)

    step("5. Відновлення після аварії",
         "вебклієнт: «Вимкнено», закрити сповіщення; блокування на пристрої знімає технік")
    iot("sim normal", 1)
    iot(f"unlock {PIN}", 1)
    iot("clear-fault", 1)

    step("6. Мобільний клієнт техніка",
         f"{WEB}/m.html (технік: technician@aquacontour.local): QR-код об'єкта, чек-лист, акт без мережі")

    step("7. Адміністрування серверної частини",
         "вебклієнт, вхід адміністратора: Користувачі (блокування), Налаштування, Журнал дій, Дані, Прошивки, Сертифікати, Стан системи")

    step("8. Налаштування IoT-клієнта",
         "порівняйте значення з тим, що бачить сервер (версія прошивки в картці контуру)")
    iot("show", 1)
    iot("interval report 10", 1)
    iot("power eco", 1)
    iot("defaults", 1)
    iot("show", 1)

    step("9. Мережа й перезавантаження: покази не втрачаються",
         "вебклієнт: графіки без пропусків після відновлення зв'язку")
    iot("sim wifi down", 1)
    print("Wi-Fi вимкнено на 20 секунд, покази накопичуються в буфері клієнта...")
    time.sleep(20)
    iot("status", 1)
    iot("sim wifi up", 1)
    time.sleep(15)
    iot("reboot", 3)
    time.sleep(8)
    iot("status", 1)
    print("\nДемонстрацію завершено.")


if __name__ == "__main__":
    main()
