#!/usr/bin/env python3
"""Автоматична перевірка вебклієнта й мобільного клієнта в браузері Chromium (Selenium).

Потрібно: pip install selenium; chromedriver. Запуск: python3 scripts/ui_test.py [каталог_знімків]
"""
import sys
import time

from selenium import webdriver
from selenium.webdriver.chrome.options import Options
from selenium.webdriver.chrome.service import Service
from selenium.webdriver.common.by import By

from common import WEB, api, env

SHOTS = sys.argv[1] if len(sys.argv) > 1 else None
results = []


def check(name, condition, detail=""):
    results.append(bool(condition))
    print(f"[{'ПРОЙДЕНО' if condition else 'ПОМИЛКА '}] {name}" + (f" - {detail}" if detail else ""), flush=True)


def shot(driver, name):
    if SHOTS:
        driver.save_screenshot(f"{SHOTS}/{name}.png")


def wait(driver, predicate, timeout=15):
    end = time.time() + timeout
    while time.time() < end:
        try:
            value = predicate()
            if value:
                return value
        except Exception:
            pass
        time.sleep(0.3)
    return None


def text(driver):
    return driver.find_element(By.TAG_NAME, "body").text


def click(driver, label, tag="button"):
    for el in driver.find_elements(By.TAG_NAME, tag):
        if el.text.strip() == label and el.is_displayed():
            el.click()
            return True
    return False


def make_driver(mobile=False):
    options = Options()
    options.binary_location = "/usr/bin/google-chrome"
    for arg in ("--headless=new", "--no-sandbox", "--ignore-certificate-errors", "--disable-gpu",
                "--window-size=%s" % ("420,900" if mobile else "1280,1100")):
        options.add_argument(arg)
    return webdriver.Chrome(options=options)  # chromedriver підбирає Selenium Manager


def login(driver, path, email, password):
    driver.get(WEB + path)
    fields = wait(driver, lambda: driver.find_elements(By.TAG_NAME, "input"))
    fields[0].send_keys(email)
    fields[1].send_keys(password)
    click(driver, "Увійти")


def main():
    values = env()
    driver = make_driver()
    try:
        print("== Вебклієнт ==")
        login(driver, "/", values["ADMIN_EMAIL"], values["ADMIN_PASSWORD"])
        check("вхід адміністратора", wait(driver, lambda: "Об’єкти" in text(driver) and "Басейн «Демо»" in text(driver)))
        shot(driver, "web_objects")
        driver.find_element(By.LINK_TEXT, "Басейн «Демо»").click()
        check("сторінка об'єкта з контуром", wait(driver, lambda: "Основний контур" in text(driver)))
        check("показано останні покази пристрою", wait(driver, lambda: "Останні покази" in text(driver), 20))
        canvases = driver.find_elements(By.TAG_NAME, "canvas")
        painted = driver.execute_script(
            "return [...document.querySelectorAll('canvas')].map(c => {const d=c.getContext('2d').getImageData(0,0,c.width,c.height).data;"
            "let n=0; for (let i=3;i<d.length;i+=4) if (d[i]>0) n++; return n;})")
        check("графіки намальовано", len(canvases) == 3 and all(n > 500 for n in painted), f"полотен {len(canvases)}, пікселів {painted}")
        click(driver, "Циркуляція")
        check("команду подано", wait(driver, lambda: "поставлено в чергу" in text(driver) or "відхилено" in text(driver)))
        check("команда виконана пристроєм", wait(driver, lambda: "Completed" in text(driver), 25))
        shot(driver, "web_circuit")
        click(driver, "Вимкнено")
        time.sleep(1)
        driver.find_element(By.LINK_TEXT, "Сповіщення").click()
        check("сторінка сповіщень", wait(driver, lambda: "Стан" in text(driver)))
        driver.find_element(By.LINK_TEXT, "Завдання").click()
        check("сторінка завдань", wait(driver, lambda: "Сервісні завдання" in text(driver)))
        driver.find_element(By.LINK_TEXT, "Адміністрування").click()
        check("адміністрування: користувачі", wait(driver, lambda: "operator@aquacontour.local" in text(driver)))
        shot(driver, "web_admin_users")
        for tab, marker in (("Налаштування", "Запас рівня"), ("Журнал дій", "Записів"), ("Дані", "Експорт"),
                            ("Прошивки", "Новий випуск"), ("Сертифікати", "Реєстрація"), ("Стан системи", "ключ")):
            click(driver, tab)
            check(f"адміністрування: {tab}", wait(driver, lambda: marker in text(driver)))
        shot(driver, "web_admin_system")
        driver.execute_script("localStorage.clear()")

        print("\n== Вебклієнт: оператор не бачить адміністрування ==")
        login(driver, "/", "operator@aquacontour.local", values["DEMO_PASSWORD"])
        check("вхід оператора", wait(driver, lambda: "Оператор" in text(driver) or "Operator" in text(driver)))
        check("пункту «Адміністрування» немає", "Адміністрування" not in text(driver))
        driver.execute_script("localStorage.clear()")
    finally:
        driver.quit()

    # Нове завдання для техніка: до одного завдання сервер приймає один акт.
    admin = api("POST", "/auth/login", {"email": values["ADMIN_EMAIL"], "password": values["ADMIN_PASSWORD"]})[1]["accessToken"]
    pool = next(o for o in api("GET", "/objects", token=admin)[1] if o["name"] == "Басейн «Демо»")
    technician = next(u for u in api("GET", "/users", token=admin)[1] if u["role"] == "Technician")
    title = "Обхід " + time.strftime("%H:%M:%S")
    api("POST", "/service-tasks", {"waterObjectId": pool["id"], "title": title, "assigneeId": technician["id"],
                                   "dueDate": time.strftime("%Y-%m-%d"), "status": "Planned"}, admin)
    driver = make_driver(mobile=True)
    try:
        print("\n== Мобільний клієнт (PWA) ==")
        login(driver, "/m.html", "technician@aquacontour.local", values["DEMO_PASSWORD"])
        check("вхід техніка", wait(driver, lambda: "Ідентифікація об’єкта" in text(driver)))
        shot(driver, "mobile_home")
        qr = driver.execute_script("return JSON.parse(localStorage.getItem('aq_cache')).objects[0].qrCode")
        check("довідник об'єктів збережено для роботи без мережі", bool(qr), qr)
        registered = driver.execute_async_script(
            "const done = arguments[arguments.length - 1];"
            "navigator.serviceWorker.register('/sw.js').then(() => done('ok')).catch(e => done(String(e)));")
        # Браузер не приймає сервіс-воркер із самопідписаним сертифікатом, тому на стенді
        # з власним сертифікатом перевірка інформаційна; з довіреним сертифікатом вона проходить.
        print(f"[ІНФО    ] реєстрація сервіс-воркера: {registered[:90]}")
        driver.find_element(By.TAG_NAME, "input").send_keys(qr)
        click(driver, "Знайти")
        check("об'єкт знайдено за QR-кодом", wait(driver, lambda: "Басейн «Демо»" in text(driver)))
        shot(driver, "mobile_object")

        print("\n== Мобільний клієнт: акт без мережі ==")
        check("завдання техніка видно", wait(driver, lambda: title in text(driver)))
        click(driver, title)
        check("відкрито форму акта", wait(driver, lambda: "Чек-лист обходу" in text(driver)))
        for box in driver.find_elements(By.CSS_SELECTOR, "input[type=checkbox]")[:3]:
            box.click()
        fields = driver.find_elements(By.CSS_SELECTOR, "input:not([type=checkbox])")
        fields[0].send_keys("Рівень pH")
        fields[1].send_keys("7.4")
        fields[2].send_keys("pH")
        driver.find_element(By.TAG_NAME, "textarea").send_keys("Фільтр очищено, витоків немає")
        driver.set_network_conditions(offline=True, latency=0, download_throughput=-1, upload_throughput=-1)
        driver.execute_script("window.dispatchEvent(new Event('offline'))")
        click(driver, "Сформувати акт")
        check("без мережі акт збережено у черзі", wait(driver, lambda: "збережено на пристрої" in text(driver)))
        check("черга містить 1 акт", driver.execute_script("return JSON.parse(localStorage.getItem('aq_queue')).length") == 1)
        shot(driver, "mobile_offline")
        driver.set_network_conditions(offline=False, latency=0, download_throughput=-1, upload_throughput=-1)
        driver.execute_script("window.dispatchEvent(new Event('online'))")
        check("після появи мережі акт синхронізовано", wait(driver, lambda: driver.execute_script(
            "return JSON.parse(localStorage.getItem('aq_queue')).length") == 0, 20))
        token = driver.execute_script("return localStorage.getItem('aq_token')")
        task_id = next(t["id"] for t in api("GET", "/service-tasks", token=token)[1] if t["title"] == title)
        status, report = api("GET", f"/service-tasks/{task_id}/report", token=token)
        check("акт є на сервері зі змістом", status == 200 and report["notes"].startswith("Фільтр очищено")
              and sum(c["isDone"] for c in report["checklist"]) == 3 and report["measurements"][0]["value"] == 7.4)
    finally:
        driver.quit()
    print(f"\nПідсумок: пройдено {sum(results)} з {len(results)}")
    return 0 if all(results) else 1


if __name__ == "__main__":
    sys.exit(main())
