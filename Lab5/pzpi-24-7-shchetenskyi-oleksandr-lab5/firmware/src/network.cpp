#include "aqua/network.hpp"

namespace aqua {

void NetworkManager::configure(const NetworkSettings& settings) {
  ssid_ = settings.ssid;
  password_ = settings.password;
}

void NetworkManager::reconnect() {
  wifi_.disconnect();
  backoff_.success();
  wasConnected_ = false;
}

bool NetworkManager::update(int64_t nowMs) {
  if (!provisioned()) return false;

  if (wifi_.isConnected()) {
    if (!wasConnected_) logger_.log(LogLevel::Info, "Wi-Fi: з'єднання встановлено");
    wasConnected_ = true;
    backoff_.success();
    return true;
  }

  if (wasConnected_) {
    logger_.log(LogLevel::Warn, "Wi-Fi: з'єднання втрачено");
    wasConnected_ = false;
  }
  if (!backoff_.ready(nowMs)) return false;

  if (wifi_.connect(ssid_, password_)) {
    backoff_.success();
    wasConnected_ = true;
    logger_.log(LogLevel::Info, "Wi-Fi: з'єднання встановлено");
    return true;
  }
  int64_t delay = backoff_.nextDelayMs();
  backoff_.failure(nowMs, random_.next() % 250);
  logger_.log(LogLevel::Warn, "Wi-Fi: спроба невдала, наступна через " +
                                  std::to_string(delay / 1000) + " с");
  return false;
}

}  // namespace aqua
