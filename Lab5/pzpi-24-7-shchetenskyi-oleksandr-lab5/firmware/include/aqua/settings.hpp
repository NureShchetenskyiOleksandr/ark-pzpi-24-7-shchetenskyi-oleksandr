// Налаштування IoT-клієнта: параметри мережі та роботи, порогові значення.
#pragma once

#include <optional>
#include <string>
#include <vector>

#include "hal.hpp"
#include "json.hpp"

namespace aqua {

enum class PowerMode {
  Normal,  // постійне з'єднання, часті виміри
  Eco,     // рідші виміри й обмін, поки помпа вимкнена
  Sleep    // глибокий сон між циклами, поки помпа вимкнена
};

const char* toString(PowerMode mode);
std::optional<PowerMode> parsePowerMode(const std::string& text);

struct NetworkSettings {
  std::string ssid;
  std::string password;
  std::string serverHost = "127.0.0.1";
  uint16_t serverPort = 8088;
  bool useTls = false;
  std::string deviceKey;
};

struct RuntimeSettings {
  int sampleIntervalS = 5;
  int reportIntervalS = 30;
  int pollIntervalS = 10;
  int configIntervalS = 60;
  int sleepIntervalS = 300;
  int bufferCapacity = 720;
  int batchSize = 100;
  PowerMode power = PowerMode::Normal;
  bool autoUpdate = true;
  int bleWindowS = 600;  // скільки секунд після запуску відкрито BLE; 0 - лише за командою ble on
};

/// Порогові значення. Частину задає сервер для контуру, maxCurrentA - апаратна межа пристрою.
struct Thresholds {
  double minLevelCm = 20;
  double minFlowLpm = 10;
  double hysteresisCm = 3;
  int maxRunMinutes = 240;
  int filterWindow = 3;
  int dryRunSeconds = 10;
  double currentDeviationPercent = 25;
  double baselineCurrentA = 0;  // 0 - ще не відкалібровано
  int commandTtlSeconds = 120;
  double maxCurrentA = 8;       // не змінюється сервером

  bool operator==(const Thresholds& o) const {
    return minLevelCm == o.minLevelCm && minFlowLpm == o.minFlowLpm &&
           hysteresisCm == o.hysteresisCm && maxRunMinutes == o.maxRunMinutes &&
           filterWindow == o.filterWindow && dryRunSeconds == o.dryRunSeconds &&
           currentDeviationPercent == o.currentDeviationPercent &&
           baselineCurrentA == o.baselineCurrentA && commandTtlSeconds == o.commandTtlSeconds &&
           maxCurrentA == o.maxCurrentA;
  }
};

struct Settings {
  int schema = 1;
  NetworkSettings net;
  RuntimeSettings run;
  Thresholds limits;
  std::string pinHash;  // SHA-256 від PIN-коду сервісного режиму

  /// Пороги задано технік у сервісному режимі: сервер їх не перезаписує.
  bool localLimits = false;
};

constexpr const char* kDefaultPin = "000000";

/// Заводські значення без мережевих даних і ключа.
Settings factoryDefaults();

/// Порожній список означає, що значення припустимі.
std::vector<std::string> validate(const Settings& settings);

std::string toJson(const Settings& settings);
std::optional<Settings> settingsFromJson(const std::string& text);

/// Застосовує відповідь сервера GET /device/config; повертає false і не змінює нічого,
/// якщо значення виходять за допустимі межі.
bool applyServerConfig(const json::Value& config, Thresholds& limits, std::string& error);

class SettingsStore {
 public:
  explicit SettingsStore(Storage& storage) : storage_(storage) {}

  /// Завантажує збережене; за відсутності або пошкодження повертає заводські значення.
  Settings load(bool* usedDefaults = nullptr);
  bool save(const Settings& settings);

  /// Відновлює робочі параметри, лишаючи мережу, ключ пристрою та PIN.
  Settings restoreOperationalDefaults(const Settings& current);

  /// Видаляє все: налаштування, буфер, журнал команд, блокування.
  void factoryReset();

 private:
  Storage& storage_;
};

}  // namespace aqua
