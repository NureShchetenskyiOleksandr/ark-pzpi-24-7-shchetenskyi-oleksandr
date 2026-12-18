// Точка входу прошивки ESP32: збирає апаратні модулі й запускає головний цикл пристрою.
#include <Arduino.h>

#include <memory>

#include "aqua/device.hpp"
#include "esp32_hal.hpp"

namespace {

esp32::Clock32 clockSource;
esp32::Random32 randomSource;
esp32::SerialLogger logger;
esp32::SensorSuite sensors;
esp32::PumpOutput pump;
esp32::StopButton button;
esp32::FlashStorage storage;
esp32::HttpClient32 http;
esp32::WifiStation wifi;
esp32::PowerManager32 power;
esp32::OtaUpdater updater;
esp32::BleServiceChannel ble;

aqua::Hardware hardware{clockSource, randomSource, logger, sensors, pump, button,
                        storage,     http,         wifi,   power,   updater, ble};
std::unique_ptr<aqua::Device> device;
String serialLine;

}  // namespace

void setup() {
  pump.begin();  // насамперед: помпа вимкнена до будь-якої іншої ініціалізації
  Serial.begin(115200);
  button.begin();
  sensors.begin();
  ble.begin();  // радіо лишається закритим, доки пристрій не відкриє сервісне вікно
  if (!storage.begin()) Serial.println("УВАГА: файлова система не змонтована");

  device = std::make_unique<aqua::Device>(hardware);
  device->boot();
}

void loop() {
  // Сервісна консоль через UART: рядки команд, що закінчуються переводом рядка.
  while (Serial.available()) {
    char c = static_cast<char>(Serial.read());
    if (c == '\n' || c == '\r') {
      if (serialLine.length() > 0) {
        Serial.println(device->console(serialLine.c_str()).c_str());
        serialLine = "";
      }
    } else if (serialLine.length() < 200) {
      serialLine += c;
    }
  }
  device->step();
  delay(50);
}
