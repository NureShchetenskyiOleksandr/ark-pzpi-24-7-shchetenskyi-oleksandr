// Інтерфейси апаратного рівня (HAL). Уся логіка пристрою залежить лише від них,
// тому однаковий код працює на ESP32 і в симуляторі на комп'ютері.
#pragma once

#include <cstddef>
#include <cstdint>
#include <functional>
#include <optional>
#include <string>
#include <utility>
#include <vector>

namespace aqua {

/// Режими контуру збігаються з режимами серверної частини.
enum class Mode { Off, Circulation, Fountain, Service, EmergencyStop };

const char* toString(Mode mode);
std::optional<Mode> parseMode(const std::string& text);

inline bool isRunning(Mode mode) {
  return mode == Mode::Circulation || mode == Mode::Fountain || mode == Mode::Service;
}

/// Один вимір усіх датчиків; valid = false, якщо датчик не відповів.
struct Sample {
  double levelCm = 0;
  double temperatureC = 0;
  double flowLpm = 0;
  double currentA = 0;
  bool valid = true;
};

enum class LogLevel { Info, Warn, Error };

class Clock {
 public:
  virtual ~Clock() = default;
  /// Монотонний час від запуску, мс; не залежить від синхронізації за NTP.
  virtual int64_t monotonicMs() const = 0;
  /// Календарний час UTC, мс від 1970 року; до синхронізації може бути хибним.
  virtual int64_t unixMs() const = 0;
  virtual void sleepMs(int64_t ms) = 0;
};

class Random {
 public:
  virtual ~Random() = default;
  virtual uint32_t next() = 0;
};

class Logger {
 public:
  virtual ~Logger() = default;
  virtual void log(LogLevel level, const std::string& message) = 0;
};

class SensorBank {
 public:
  virtual ~SensorBank() = default;
  virtual Sample read() = 0;
};

class PumpDriver {
 public:
  virtual ~PumpDriver() = default;
  /// Вимкнення (Off, EmergencyStop) має виконуватися завжди.
  virtual void apply(Mode mode) = 0;
  virtual Mode mode() const = 0;
};

class EmergencyButton {
 public:
  virtual ~EmergencyButton() = default;
  virtual bool pressed() = 0;
};

/// Енергонезалежне сховище іменованих текстових блоків (NVS або файлова система).
class Storage {
 public:
  virtual ~Storage() = default;
  virtual std::optional<std::string> read(const std::string& name) = 0;
  /// Запис має бути атомарним: або новий вміст, або попередній.
  virtual bool write(const std::string& name, const std::string& content) = 0;
  virtual void remove(const std::string& name) = 0;
  virtual void clear() = 0;
};

struct HttpRequest {
  std::string method;
  std::string path;
  std::vector<std::pair<std::string, std::string>> headers;
  std::string body;
};

struct HttpResponse {
  int status = 0;  // 0 - мережева помилка
  std::string body;
  std::string error;
  bool ok() const { return status >= 200 && status < 300; }
};

using BodySink = std::function<bool(const uint8_t* data, size_t size)>;

class HttpTransport {
 public:
  virtual ~HttpTransport() = default;
  virtual void setServer(const std::string& host, uint16_t port, bool useTls) = 0;
  /// Якщо задано sink, тіло відповіді передається йому частинами (для прошивки).
  virtual HttpResponse send(const HttpRequest& request, const BodySink& sink = nullptr) = 0;
};

class WifiLink {
 public:
  virtual ~WifiLink() = default;
  virtual bool connect(const std::string& ssid, const std::string& password) = 0;
  virtual bool isConnected() = 0;
  virtual void disconnect() = 0;
};

class PowerControl {
 public:
  virtual ~PowerControl() = default;
  /// На ESP32 після глибокого сну програма запускається спочатку.
  virtual void deepSleep(int64_t ms) = 0;
  virtual void reboot() = 0;
};

/// Подвійний розділ прошивки: новий образ пишеться у вільний розділ,
/// а завантажувач повертається до старого, якщо новий не підтверджено.
class FirmwareUpdater {
 public:
  virtual ~FirmwareUpdater() = default;
  virtual std::string runningVersion() = 0;
  virtual bool begin(size_t size) = 0;
  virtual bool write(const uint8_t* data, size_t size) = 0;
  /// Завершує запис і призначає новий образ для наступного запуску.
  virtual bool finish() = 0;
  virtual void abort() = 0;
  /// Чи щойно запустився образ, який ще не підтверджено.
  virtual bool bootPending() = 0;
  virtual bool selfTest() = 0;
  virtual void confirm() = 0;
  virtual void rollback() = 0;
};

/// Канал сервісного режиму (BLE): текстові рядки команд і відповіді консолі.
/// Канал вмикається лише на час сервісного вікна, щоб не лишати радіо відкритим.
class ServiceChannel {
 public:
  virtual ~ServiceChannel() = default;
  virtual void setEnabled(bool enabled) = 0;
  virtual bool enabled() const = 0;
  /// Чи підключено зараз клієнта (телефон техніка).
  virtual bool connected() const = 0;
  /// Повертає наступний повний рядок команди, якщо він надійшов.
  virtual bool readLine(std::string& line) = 0;
  /// Надсилає відповідь; канал сам позначає її кінець і розбиває на пакети.
  virtual void write(const std::string& message) = 0;
};

/// Усе, що потрібно пристрою від апаратного забезпечення.
struct Hardware {
  Clock& clock;
  Random& random;
  Logger& logger;
  SensorBank& sensors;
  PumpDriver& pump;
  EmergencyButton& button;
  Storage& storage;
  HttpTransport& http;
  WifiLink& wifi;
  PowerControl& power;
  FirmwareUpdater& updater;
  ServiceChannel& service;
};

}  // namespace aqua
