// Головний автомат IoT-клієнта: вимірювання, захист, обмін із сервером, налаштування.
#pragma once

#include <memory>
#include <string>
#include <vector>

#include "backoff.hpp"
#include "buffer.hpp"
#include "commands.hpp"
#include "console.hpp"
#include "filters.hpp"
#include "hal.hpp"
#include "network.hpp"
#include "ota.hpp"
#include "power.hpp"
#include "safety.hpp"
#include "server_client.hpp"
#include "settings.hpp"

namespace aqua {

/// Що платформа має зробити після завершення кроку.
struct ExitRequest {
  enum class Kind { None, Reboot, DeepSleep };
  Kind kind = Kind::None;
  int64_t sleepMs = 0;
};

class Device : public ConsoleHost {
 public:
  explicit Device(Hardware& hw);

  /// Початкове завантаження: помпа вимкнена, налаштування й черги відновлено зі сховища.
  void boot();

  /// Один крок головного циклу; не блокує довше за одне звернення до мережі.
  void step();

  ExitRequest exitRequest() const { return exit_; }

  std::string console(const std::string& line) { return console_.execute(line); }

  // Стан для діагностики та тестів.
  bool ready() const { return ready_; }
  Mode pumpMode() const { return hw_.pump.mode(); }
  Fault fault() const { return safety_.latched(); }
  size_t buffered() const { return buffer_.size(); }
  const Sample& lastSample() const { return filtered_; }
  bool serverReachable() const { return serverReachable_; }

  // ConsoleHost
  const Settings& settings() const override { return settings_; }
  bool applySettings(const Settings& settings, std::string& error) override;
  std::string statusText() override;
  std::string eventLog() override;
  bool clearFault(std::string& why) override;
  void stopPump() override;
  void restoreDefaults() override;
  void factoryReset() override;
  void requestReboot() override;
  std::string updateCommand(bool apply) override;
  bool startCalibration(std::string& why) override;
  std::string diagnostics() override;
  void setBle(bool on) override;
  std::string bleStatus() override;

 private:
  void takeSample(int64_t now);
  void applyDerivedSettings();
  void pollCommands(int64_t now);
  void reportResults(int64_t now);
  void reportTelemetry(int64_t now);
  void refreshConfig(int64_t now);
  std::string installOffer(const DeviceConfig& config, bool manual);
  void noteOutcome(Outcome outcome, int64_t now);
  void checkSleep(int64_t now);
  void event(LogLevel level, const std::string& text);
  void stopForSafety(const std::string& reason);
  void checkButton(int64_t now);
  void serviceChannel(int64_t now);
  void collectCalibration();

  Hardware& hw_;
  Settings settings_;
  SettingsStore store_;
  TelemetryBuffer buffer_;
  CommandJournal journal_;
  SafetyMonitor safety_;
  ServerClient client_;
  NetworkManager network_;
  OtaManager ota_;
  CommandExecutor executor_;
  ServiceConsole console_;
  Backoff serverBackoff_{2000, 60000};

  SignalPipeline level_, temperature_, flow_, current_;
  int pipelineWindow_ = 3;
  Sample filtered_;
  bool filteredFresh_ = false;
  int goodSamples_ = 0;
  bool ready_ = false;

  static constexpr int64_t kNever = -(int64_t{1} << 50);
  int64_t lastSample_ = kNever;
  int64_t lastPoll_ = kNever;
  int64_t lastReport_ = kNever;
  int64_t lastConfig_ = kNever;
  int64_t lastFlush_ = 0;
  int64_t bootMs_ = 0;
  bool cycleReported_ = false;
  bool cyclePolled_ = false;
  bool pendingConfirm_ = false;
  bool serverReachable_ = false;
  bool clockWarned_ = false;
  bool provisionWarned_ = false;
  bool bleForced_ = false;
  bool bleOff_ = false;
  bool calibrating_ = false;
  std::vector<double> calibrationSamples_;
  ExitRequest exit_;
  std::vector<std::string> events_;
};

}  // namespace aqua
