// Реалізація HAL для ESP32 (Arduino-ESP32): справжні датчики, Wi-Fi, флеш і OTA.
#pragma once

#include <Arduino.h>

#include "aqua/hal.hpp"

namespace esp32 {

using namespace aqua;

class Clock32 : public Clock {
 public:
  int64_t monotonicMs() const override { return static_cast<int64_t>(millis()); }
  int64_t unixMs() const override;
  void sleepMs(int64_t ms) override { delay(static_cast<uint32_t>(ms)); }
};

class Random32 : public Random {
 public:
  uint32_t next() override { return esp_random(); }
};

class SerialLogger : public Logger {
 public:
  void log(LogLevel level, const std::string& message) override;
};

/// LittleFS; запис через тимчасовий файл і перейменування, щоб перебій живлення не псував дані.
class FlashStorage : public Storage {
 public:
  bool begin();
  std::optional<std::string> read(const std::string& name) override;
  bool write(const std::string& name, const std::string& content) override;
  void remove(const std::string& name) override;
  void clear() override;
};

class SensorSuite : public SensorBank {
 public:
  void begin();
  Sample read() override;
};

class PumpOutput : public PumpDriver {
 public:
  void begin();
  void apply(Mode mode) override;
  Mode mode() const override { return mode_; }

 private:
  Mode mode_ = Mode::Off;
};

class StopButton : public EmergencyButton {
 public:
  void begin();
  /// Контакт нормально замкнений: обрив проводу сприймається як натиснута кнопка.
  bool pressed() override;
};

class HttpClient32 : public HttpTransport {
 public:
  void setServer(const std::string& host, uint16_t port, bool useTls) override;
  HttpResponse send(const HttpRequest& request, const BodySink& sink = nullptr) override;

 private:
  std::string host_;
  uint16_t port_ = 80;
  bool tls_ = false;
};

class WifiStation : public WifiLink {
 public:
  bool connect(const std::string& ssid, const std::string& password) override;
  bool isConnected() override;
  void disconnect() override;
};

class PowerManager32 : public PowerControl {
 public:
  void deepSleep(int64_t ms) override;
  void reboot() override;
};

/// Подвійний розділ застосунку (OTA_0/OTA_1) із відкатом, який забезпечує завантажувач ESP-IDF.
class OtaUpdater : public FirmwareUpdater {
 public:
  std::string runningVersion() override { return AQUA_FW_VERSION; }
  bool begin(size_t size) override;
  bool write(const uint8_t* data, size_t size) override;
  bool finish() override;
  void abort() override;
  bool bootPending() override;
  bool selfTest() override;
  void confirm() override;
  void rollback() override;
};

/// Сервісний режим через BLE: сервіс типу Nordic UART (рядки команд у RX, відповіді в TX).
/// Кожна відповідь завершується байтом 0x04 (EOT), щоб застосунок знав, що вона повна.
class BleServiceChannel : public ServiceChannel {
 public:
  static constexpr const char* kServiceUuid = "6E400001-B5A3-F393-E0A9-E50E24DCCA9E";
  static constexpr const char* kRxUuid = "6E400002-B5A3-F393-E0A9-E50E24DCCA9E";  // запис
  static constexpr const char* kTxUuid = "6E400003-B5A3-F393-E0A9-E50E24DCCA9E";  // сповіщення

  void begin();
  void setEnabled(bool enabled) override;
  bool enabled() const override { return enabled_; }
  bool connected() const override { return connected_; }
  bool readLine(std::string& line) override;
  void write(const std::string& message) override;

  // Викликаються з задачі BLE.
  void onReceive(const std::string& bytes);
  void onConnection(bool connected);

 private:
  bool enabled_ = false;
  volatile bool connected_ = false;
};

}  // namespace esp32
