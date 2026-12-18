#include "aqua/ota.hpp"

#include <cstdio>

#include "aqua/sha256.hpp"

namespace aqua {
namespace {

bool parseVersion(const std::string& text, int out[3]) {
  int consumed = 0;
  if (std::sscanf(text.c_str(), "%d.%d.%d%n", &out[0], &out[1], &out[2], &consumed) != 3) return false;
  return static_cast<size_t>(consumed) == text.size() && out[0] >= 0 && out[1] >= 0 && out[2] >= 0;
}

}  // namespace

int compareVersions(const std::string& left, const std::string& right) {
  int a[3], b[3];
  if (!parseVersion(left, a) || !parseVersion(right, b)) return 2;
  for (int i = 0; i < 3; i++) {
    if (a[i] != b[i]) return a[i] < b[i] ? -1 : 1;
  }
  return 0;
}

OtaResult OtaManager::install(const FirmwareOffer& offer) {
  std::string running = updater_.runningVersion();
  int order = compareVersions(running, offer.version);
  if (order == 2) return {OtaStatus::Skipped, "некоректна версія: " + offer.version};
  if (order >= 0) return {OtaStatus::Skipped, "поточна версія " + running + " не старіша за запропоновану"};
  if (offer.size == 0 || offer.size > kMaxImageBytes) {
    return {OtaStatus::Failed, "недопустимий розмір образу"};
  }
  if (offer.sha256.size() != 64) return {OtaStatus::Failed, "сервер не надав контрольну суму"};

  logger_.log(LogLevel::Info, "оновлення: завантаження версії " + offer.version + " (" +
                                  std::to_string(offer.size) + " байт)");
  if (!updater_.begin(offer.size)) return {OtaStatus::Failed, "немає місця для образу"};

  Sha256 hash;
  size_t received = 0;
  bool writeFailed = false;
  Outcome outcome = client_.downloadFirmware(offer.version, [&](const uint8_t* data, size_t size) {
    if (received + size > offer.size) return false;  // більше, ніж заявлено
    hash.update(data, size);
    if (!updater_.write(data, size)) {
      writeFailed = true;
      return false;
    }
    received += size;
    return true;
  });

  if (outcome != Outcome::Ok || writeFailed || received != offer.size) {
    updater_.abort();
    return {OtaStatus::Failed, writeFailed ? "помилка запису образу"
                                           : "завантаження не завершено: " + client_.lastError()};
  }
  if (hash.hexDigest() != offer.sha256) {
    updater_.abort();
    return {OtaStatus::Failed, "контрольна сума образу не збігається"};
  }
  if (!updater_.finish()) {
    updater_.abort();
    return {OtaStatus::Failed, "образ не пройшов перевірку завантажувача"};
  }
  return {OtaStatus::Installed, "версію " + offer.version + " записано, потрібне перезавантаження"};
}

}  // namespace aqua
