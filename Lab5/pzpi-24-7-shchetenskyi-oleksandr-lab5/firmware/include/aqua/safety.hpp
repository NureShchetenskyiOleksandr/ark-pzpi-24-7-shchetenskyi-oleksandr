// Локальні захисні блокування. Вони працюють без мережі, мають найвищий пріоритет
// і не можуть бути скасовані командою із сервера.
#pragma once

#include <string>

#include "hal.hpp"
#include "settings.hpp"

namespace aqua {

enum class Fault {
  None,
  EmergencyStop,  // натиснута кнопка зупинки
  DryRun,         // робота без потоку води
  Overcurrent,    // струм вище апаратної межі
  SensorFault     // датчик не відповідає
};

const char* toString(Fault fault);

/// Ознаки, які зберігаються між перезапусками: Off не знімає блокування DryRun.
bool isLatched(Fault fault);

struct SafetyInput {
  int64_t nowMs = 0;
  Sample sample;          // відфільтровані значення
  bool pumpRunning = false;
  bool buttonPressed = false;
};

struct SafetyVerdict {
  bool stopPump = false;
  Fault fault = Fault::None;
  std::string reason;
};

class SafetyMonitor {
 public:
  SafetyMonitor(Storage& storage, const Thresholds& limits)
      : storage_(storage), limits_(&limits) {}

  /// Відновлює збережене блокування; після перезапуску помпа лишається вимкненою.
  void load();

  SafetyVerdict evaluate(const SafetyInput& input);

  /// Чи можна запустити помпу зараз; інакше пояснює причину.
  bool canStart(const Sample& sample, std::string& why) const;

  void pumpStarted(int64_t nowMs);
  void pumpStopped();

  Fault latched() const { return latched_; }

  /// Знімає блокування, якщо його причину усунено (кнопку відпущено).
  bool clearLatched(bool buttonPressed, std::string& why);

 private:
  void latch(Fault fault);

  Storage& storage_;
  const Thresholds* limits_;
  Fault latched_ = Fault::None;
  int64_t startedAtMs_ = -1;
  int64_t noFlowSinceMs_ = -1;
  int64_t overCurrentSinceMs_ = -1;
  int invalidSamples_ = 0;
};

}  // namespace aqua
