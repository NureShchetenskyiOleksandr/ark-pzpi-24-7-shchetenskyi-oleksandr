// Оновлення прошивки «по повітрю»: завантаження, перевірка SHA-256, запис у вільний розділ.
#pragma once

#include <string>

#include "hal.hpp"
#include "server_client.hpp"

namespace aqua {

enum class OtaStatus { Installed, Skipped, Failed };

struct OtaResult {
  OtaStatus status;
  std::string message;
};

/// Порівняння версій «основна.мала.виправлення»; -1, 0, 1 або 2 для некоректного запису.
int compareVersions(const std::string& left, const std::string& right);

class OtaManager {
 public:
  OtaManager(FirmwareUpdater& updater, ServerClient& client, Logger& logger)
      : updater_(updater), client_(client), logger_(logger) {}

  /// Встановлює образ, якщо він новіший за поточний. Після Installed потрібне перезавантаження.
  OtaResult install(const FirmwareOffer& offer);

  static constexpr size_t kMaxImageBytes = 4 * 1024 * 1024;

 private:
  FirmwareUpdater& updater_;
  ServerClient& client_;
  Logger& logger_;
};

}  // namespace aqua
