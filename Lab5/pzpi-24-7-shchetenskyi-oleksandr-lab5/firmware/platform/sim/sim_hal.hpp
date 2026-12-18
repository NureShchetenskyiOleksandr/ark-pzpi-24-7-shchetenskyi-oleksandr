// Реалізація HAL для запуску на комп'ютері: модель басейну замість апаратури.
#pragma once

#include <deque>
#include <memory>
#include <random>
#include <string>

#include "aqua/hal.hpp"

namespace sim {

using namespace aqua;

class SystemClock : public Clock {
 public:
  int64_t monotonicMs() const override;
  int64_t unixMs() const override;
  void sleepMs(int64_t ms) override;
};

class SystemRandom : public Random {
 public:
  uint32_t next() override { return engine_(); }

 private:
  std::mt19937 engine_{std::random_device{}()};
};

class ConsoleLogger : public Logger {
 public:
  explicit ConsoleLogger(const Clock& clock) : clock_(clock), start_(clock.monotonicMs()) {}
  void log(LogLevel level, const std::string& message) override;

 private:
  const Clock& clock_;
  int64_t start_;
};

/// Файлова система як енергонезалежне сховище; запис через тимчасовий файл і перейменування.
class FileStorage : public Storage {
 public:
  explicit FileStorage(std::string directory);
  std::optional<std::string> read(const std::string& name) override;
  bool write(const std::string& name, const std::string& content) override;
  void remove(const std::string& name) override;
  void clear() override;
  const std::string& directory() const { return directory_; }

 private:
  std::string directory_;
};

/// HTTP/1.1 через POSIX-сокети; у симуляторі без TLS.
class PosixHttp : public HttpTransport {
 public:
  void setServer(const std::string& host, uint16_t port, bool useTls) override;
  HttpResponse send(const HttpRequest& request, const BodySink& sink = nullptr) override;

 private:
  std::string host_ = "127.0.0.1";
  uint16_t port_ = 8088;
  bool tls_ = false;
};

/// Басейн: резервуар, помпа, датчики, кнопка й Wi-Fi в одному об'єкті.
class Plant : public SensorBank, public PumpDriver, public EmergencyButton, public WifiLink {
 public:
  Plant();

  // SensorBank
  Sample read() override;
  // PumpDriver
  void apply(Mode mode) override;
  Mode mode() const override { return mode_; }
  // EmergencyButton
  bool pressed() override { return buttonDown_; }
  // WifiLink
  bool connect(const std::string& ssid, const std::string& password) override;
  bool isConnected() override { return wifiUp_ && connected_; }
  void disconnect() override { connected_ = false; }

  /// Просуває фізичну модель на dt секунд.
  void advance(double dtSeconds);

  /// Команди інжекції несправностей; повертає текст відповіді.
  std::string inject(const std::string& line);

 private:
  double noise(double amplitude);

  Mode mode_ = Mode::Off;
  double level_ = 60;
  double temperature_ = 24;
  double flow_ = 0;
  double current_ = 0.0;
  double leakCmPerMin_ = 0;
  bool dry_ = false;
  bool overcurrent_ = false;
  bool sensorsDead_ = false;
  bool spikeOnce_ = false;
  bool buttonDown_ = false;
  bool wifiUp_ = true;
  bool connected_ = false;
  bool noisy_ = true;
  std::mt19937 rng_{42};
};

class SimPower : public PowerControl {
 public:
  void deepSleep(int64_t ms) override { sleepMs_ = ms; sleeping_ = true; }
  void reboot() override { rebootRequested_ = true; }
  bool sleeping() const { return sleeping_; }
  int64_t sleepMs() const { return sleepMs_; }
  bool rebootRequested() const { return rebootRequested_; }
  void reset() { sleeping_ = rebootRequested_ = false; sleepMs_ = 0; }

 private:
  bool sleeping_ = false;
  bool rebootRequested_ = false;
  int64_t sleepMs_ = 0;
};

/// У симуляторі BLE немає: сервісна консоль доступна через стандартний ввід.
class NullServiceChannel : public ServiceChannel {
 public:
  void setEnabled(bool enabled) override { enabled_ = enabled; }
  bool enabled() const override { return enabled_; }
  bool connected() const override { return false; }
  bool readLine(std::string&) override { return false; }
  void write(const std::string&) override {}

 private:
  bool enabled_ = false;
};

/// Подвійний розділ прошивки в файлах: образ активується під час «перезавантаження».
class SimUpdater : public FirmwareUpdater {
 public:
  SimUpdater(FileStorage& storage, std::string initialVersion)
      : storage_(storage), initialVersion_(std::move(initialVersion)) {}

  std::string runningVersion() override;
  bool begin(size_t size) override;
  bool write(const uint8_t* data, size_t size) override;
  bool finish() override;
  void abort() override;
  bool bootPending() override;
  bool selfTest() override;
  void confirm() override;
  void rollback() override;

  /// Завантажувач: перемикає на підготовлений образ під час перезапуску.
  void activateStaged();

 private:
  FileStorage& storage_;
  std::string initialVersion_;
  std::string staging_;
  size_t expected_ = 0;
};

}  // namespace sim
