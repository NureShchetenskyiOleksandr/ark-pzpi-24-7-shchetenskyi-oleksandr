// Сервісна консоль: налаштування пристрою на місці (UART або BLE-сервісний режим).
#pragma once

#include <string>

#include "settings.hpp"

namespace aqua {

/// Те, що консоль може робити з пристроєм; реалізує сам пристрій.
class ConsoleHost {
 public:
  virtual ~ConsoleHost() = default;
  virtual const Settings& settings() const = 0;
  virtual bool applySettings(const Settings& settings, std::string& error) = 0;
  virtual std::string statusText() = 0;
  virtual std::string eventLog() = 0;
  virtual bool clearFault(std::string& why) = 0;
  virtual void stopPump() = 0;
  virtual void restoreDefaults() = 0;
  virtual void factoryReset() = 0;
  virtual void requestReboot() = 0;
  virtual std::string updateCommand(bool apply) = 0;
  /// Починає калібрування струму справної помпи; false і причина, якщо умов немає.
  virtual bool startCalibration(std::string& why) = 0;
  virtual std::string diagnostics() = 0;
  virtual void setBle(bool on) = 0;
  virtual std::string bleStatus() = 0;
};

class ServiceConsole {
 public:
  ServiceConsole(ConsoleHost& host, Clock& clock) : host_(host), clock_(clock) {}

  /// Виконує один рядок команди й повертає текст відповіді.
  std::string execute(const std::string& line);

  bool unlocked() const { return unlocked_; }

 private:
  std::string mutating(const std::vector<std::string>& words);

  ConsoleHost& host_;
  Clock& clock_;
  bool unlocked_ = false;
  int failedAttempts_ = 0;
  int64_t lockedUntilMs_ = 0;
};

}  // namespace aqua
