// З'єднання з Wi-Fi: повторні спроби з наростаючою затримкою.
#pragma once

#include "backoff.hpp"
#include "hal.hpp"
#include "settings.hpp"

namespace aqua {

class NetworkManager {
 public:
  NetworkManager(WifiLink& wifi, Random& random, Logger& logger)
      : wifi_(wifi), random_(random), logger_(logger) {}

  void configure(const NetworkSettings& settings);

  /// Чи задано мережу (SSID); без цього пристрій чекає на налаштування в сервісному режимі.
  bool provisioned() const { return !ssid_.empty(); }

  /// Стан Wi-Fi за результатом останнього виклику update().
  bool connected() const { return wasConnected_; }

  /// Підтримує з'єднання; повертає true, коли Wi-Fi підключено.
  bool update(int64_t nowMs);

  /// Скидає з'єднання (після зміни параметрів мережі).
  void reconnect();

  int failedAttempts() const { return backoff_.failures(); }

 private:
  WifiLink& wifi_;
  Random& random_;
  Logger& logger_;
  std::string ssid_;
  std::string password_;
  Backoff backoff_{1000, 60000};
  bool wasConnected_ = false;
};

}  // namespace aqua
