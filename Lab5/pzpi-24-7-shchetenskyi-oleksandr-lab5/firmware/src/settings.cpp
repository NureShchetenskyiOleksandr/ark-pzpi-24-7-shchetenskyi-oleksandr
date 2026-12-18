#include "aqua/settings.hpp"

#include <cctype>
#include <cmath>
#include <sstream>

#include "aqua/sha256.hpp"

namespace aqua {
namespace {

constexpr const char* kSettingsFile = "settings.json";

bool inRange(double value, double low, double high) {
  return std::isfinite(value) && value >= low && value <= high;
}

void checkLimits(const Thresholds& t, std::vector<std::string>& problems) {
  if (!inRange(t.minLevelCm, 0, 1000)) problems.push_back("minLevelCm: 0..1000");
  if (!inRange(t.minFlowLpm, 0, 10000)) problems.push_back("minFlowLpm: 0..10000");
  if (!inRange(t.hysteresisCm, 0, 100)) problems.push_back("hysteresisCm: 0..100");
  if (t.maxRunMinutes < 1 || t.maxRunMinutes > 1440) problems.push_back("maxRunMinutes: 1..1440");
  if (t.filterWindow < 1 || t.filterWindow > 15) problems.push_back("filterWindow: 1..15");
  if (t.dryRunSeconds < 1 || t.dryRunSeconds > 600) problems.push_back("dryRunSeconds: 1..600");
  if (!inRange(t.currentDeviationPercent, 1, 100)) problems.push_back("currentDeviationPercent: 1..100");
  if (!inRange(t.baselineCurrentA, 0, 100)) problems.push_back("baselineCurrentA: 0..100");
  if (t.commandTtlSeconds < 5 || t.commandTtlSeconds > 3600) problems.push_back("commandTtlSeconds: 5..3600");
  if (!inRange(t.maxCurrentA, 0.1, 100)) problems.push_back("maxCurrentA: 0.1..100");
}

bool isHex64(const std::string& text) {
  if (text.size() != 64) return false;
  for (char c : text) {
    if (!std::isxdigit(static_cast<unsigned char>(c))) return false;
  }
  return true;
}

}  // namespace

const char* toString(PowerMode mode) {
  switch (mode) {
    case PowerMode::Normal: return "normal";
    case PowerMode::Eco: return "eco";
    case PowerMode::Sleep: return "sleep";
  }
  return "normal";
}

std::optional<PowerMode> parsePowerMode(const std::string& text) {
  for (PowerMode mode : {PowerMode::Normal, PowerMode::Eco, PowerMode::Sleep}) {
    if (text == toString(mode)) return mode;
  }
  return std::nullopt;
}

Settings factoryDefaults() {
  Settings settings;
  settings.pinHash = sha256Hex(kDefaultPin);
  return settings;
}

std::vector<std::string> validate(const Settings& s) {
  std::vector<std::string> problems;
  if (s.net.serverHost.empty() || s.net.serverHost.size() > 253) problems.push_back("serverHost");
  if (s.net.serverPort == 0) problems.push_back("serverPort: 1..65535");
  if (s.net.ssid.size() > 32) problems.push_back("ssid: до 32 символів");
  if (s.net.password.size() > 63) problems.push_back("password: до 63 символів");
  if (s.run.sampleIntervalS < 1 || s.run.sampleIntervalS > 3600) problems.push_back("sampleIntervalS: 1..3600");
  if (s.run.reportIntervalS < 1 || s.run.reportIntervalS > 86400) problems.push_back("reportIntervalS: 1..86400");
  if (s.run.pollIntervalS < 1 || s.run.pollIntervalS > 3600) problems.push_back("pollIntervalS: 1..3600");
  if (s.run.configIntervalS < 5 || s.run.configIntervalS > 86400) problems.push_back("configIntervalS: 5..86400");
  if (s.run.sleepIntervalS < 5 || s.run.sleepIntervalS > 86400) problems.push_back("sleepIntervalS: 5..86400");
  if (s.run.bufferCapacity < 10 || s.run.bufferCapacity > 5000) problems.push_back("bufferCapacity: 10..5000");
  if (s.run.batchSize < 1 || s.run.batchSize > 500) problems.push_back("batchSize: 1..500");
  if (s.run.bleWindowS < 0 || s.run.bleWindowS > 86400) problems.push_back("bleWindowS: 0..86400");
  if (!isHex64(s.pinHash)) problems.push_back("pinHash");
  checkLimits(s.limits, problems);
  return problems;
}

std::string toJson(const Settings& s) {
  using json::number;
  using json::quote;
  std::ostringstream out;
  out << "{\"schema\":" << s.schema << ",\"net\":{\"ssid\":" << quote(s.net.ssid)
      << ",\"password\":" << quote(s.net.password) << ",\"serverHost\":" << quote(s.net.serverHost)
      << ",\"serverPort\":" << s.net.serverPort << ",\"useTls\":" << (s.net.useTls ? "true" : "false")
      << ",\"deviceKey\":" << quote(s.net.deviceKey) << "},\"run\":{\"sampleIntervalS\":"
      << s.run.sampleIntervalS << ",\"reportIntervalS\":" << s.run.reportIntervalS
      << ",\"pollIntervalS\":" << s.run.pollIntervalS << ",\"configIntervalS\":" << s.run.configIntervalS
      << ",\"sleepIntervalS\":" << s.run.sleepIntervalS << ",\"bufferCapacity\":" << s.run.bufferCapacity
      << ",\"batchSize\":" << s.run.batchSize << ",\"power\":" << quote(toString(s.run.power))
      << ",\"autoUpdate\":" << (s.run.autoUpdate ? "true" : "false")
      << ",\"bleWindowS\":" << s.run.bleWindowS << "},\"limits\":{\"minLevelCm\":"
      << number(s.limits.minLevelCm) << ",\"minFlowLpm\":" << number(s.limits.minFlowLpm)
      << ",\"hysteresisCm\":" << number(s.limits.hysteresisCm)
      << ",\"maxRunMinutes\":" << s.limits.maxRunMinutes << ",\"filterWindow\":" << s.limits.filterWindow
      << ",\"dryRunSeconds\":" << s.limits.dryRunSeconds
      << ",\"currentDeviationPercent\":" << number(s.limits.currentDeviationPercent)
      << ",\"baselineCurrentA\":" << number(s.limits.baselineCurrentA)
      << ",\"commandTtlSeconds\":" << s.limits.commandTtlSeconds
      << ",\"maxCurrentA\":" << number(s.limits.maxCurrentA) << "},\"pinHash\":" << quote(s.pinHash)
      << ",\"localLimits\":" << (s.localLimits ? "true" : "false") << "}";
  return out.str();
}

std::optional<Settings> settingsFromJson(const std::string& text) {
  auto parsed = json::parse(text);
  if (!parsed || !parsed->isObject()) return std::nullopt;
  const json::Value& root = *parsed;
  Settings s = factoryDefaults();
  const auto& net = root["net"];
  const auto& run = root["run"];
  const auto& lim = root["limits"];

  s.schema = static_cast<int>(root["schema"].asNumber(s.schema));
  s.net.ssid = net["ssid"].asString(s.net.ssid);
  s.net.password = net["password"].asString(s.net.password);
  s.net.serverHost = net["serverHost"].asString(s.net.serverHost);
  s.net.serverPort = static_cast<uint16_t>(net["serverPort"].asNumber(s.net.serverPort));
  s.net.useTls = net["useTls"].asBool(s.net.useTls);
  s.net.deviceKey = net["deviceKey"].asString(s.net.deviceKey);

  s.run.sampleIntervalS = static_cast<int>(run["sampleIntervalS"].asNumber(s.run.sampleIntervalS));
  s.run.reportIntervalS = static_cast<int>(run["reportIntervalS"].asNumber(s.run.reportIntervalS));
  s.run.pollIntervalS = static_cast<int>(run["pollIntervalS"].asNumber(s.run.pollIntervalS));
  s.run.configIntervalS = static_cast<int>(run["configIntervalS"].asNumber(s.run.configIntervalS));
  s.run.sleepIntervalS = static_cast<int>(run["sleepIntervalS"].asNumber(s.run.sleepIntervalS));
  s.run.bufferCapacity = static_cast<int>(run["bufferCapacity"].asNumber(s.run.bufferCapacity));
  s.run.batchSize = static_cast<int>(run["batchSize"].asNumber(s.run.batchSize));
  s.run.power = parsePowerMode(run["power"].asString(toString(s.run.power))).value_or(s.run.power);
  s.run.autoUpdate = run["autoUpdate"].asBool(s.run.autoUpdate);
  s.run.bleWindowS = static_cast<int>(run["bleWindowS"].asNumber(s.run.bleWindowS));

  s.limits.minLevelCm = lim["minLevelCm"].asNumber(s.limits.minLevelCm);
  s.limits.minFlowLpm = lim["minFlowLpm"].asNumber(s.limits.minFlowLpm);
  s.limits.hysteresisCm = lim["hysteresisCm"].asNumber(s.limits.hysteresisCm);
  s.limits.maxRunMinutes = static_cast<int>(lim["maxRunMinutes"].asNumber(s.limits.maxRunMinutes));
  s.limits.filterWindow = static_cast<int>(lim["filterWindow"].asNumber(s.limits.filterWindow));
  s.limits.dryRunSeconds = static_cast<int>(lim["dryRunSeconds"].asNumber(s.limits.dryRunSeconds));
  s.limits.currentDeviationPercent = lim["currentDeviationPercent"].asNumber(s.limits.currentDeviationPercent);
  s.limits.baselineCurrentA = lim["baselineCurrentA"].asNumber(s.limits.baselineCurrentA);
  s.limits.commandTtlSeconds = static_cast<int>(lim["commandTtlSeconds"].asNumber(s.limits.commandTtlSeconds));
  s.limits.maxCurrentA = lim["maxCurrentA"].asNumber(s.limits.maxCurrentA);
  s.pinHash = root["pinHash"].asString(s.pinHash);
  s.localLimits = root["localLimits"].asBool(s.localLimits);

  if (!validate(s).empty()) return std::nullopt;
  return s;
}

bool applyServerConfig(const json::Value& config, Thresholds& limits, std::string& error) {
  if (!config.isObject() || !config["minWaterLevelCm"].isNumber()) {
    error = "відповідь не містить налаштувань контуру";
    return false;
  }
  Thresholds candidate = limits;
  candidate.minLevelCm = config["minWaterLevelCm"].asNumber(candidate.minLevelCm);
  candidate.minFlowLpm = config["minFlowLpm"].asNumber(candidate.minFlowLpm);
  candidate.maxRunMinutes = static_cast<int>(config["maxRunMinutes"].asNumber(candidate.maxRunMinutes));
  candidate.hysteresisCm = config["levelHysteresisCm"].asNumber(candidate.hysteresisCm);
  candidate.filterWindow = static_cast<int>(config["filterWindow"].asNumber(candidate.filterWindow));
  candidate.dryRunSeconds = static_cast<int>(config["dryRunSeconds"].asNumber(candidate.dryRunSeconds));
  candidate.currentDeviationPercent =
      config["currentDeviationPercent"].asNumber(candidate.currentDeviationPercent);
  candidate.baselineCurrentA = config["baselineCurrentA"].asNumber(candidate.baselineCurrentA);
  candidate.commandTtlSeconds =
      static_cast<int>(config["commandTtlSeconds"].asNumber(candidate.commandTtlSeconds));

  std::vector<std::string> problems;
  checkLimits(candidate, problems);
  if (!problems.empty()) {
    error = "недопустиме значення: " + problems.front();
    return false;
  }
  limits = candidate;
  return true;
}

Settings SettingsStore::load(bool* usedDefaults) {
  auto text = storage_.read(kSettingsFile);
  if (text) {
    if (auto settings = settingsFromJson(*text)) {
      if (usedDefaults) *usedDefaults = false;
      return *settings;
    }
  }
  if (usedDefaults) *usedDefaults = true;
  return factoryDefaults();
}

bool SettingsStore::save(const Settings& settings) {
  if (!validate(settings).empty()) return false;
  return storage_.write(kSettingsFile, toJson(settings));
}

Settings SettingsStore::restoreOperationalDefaults(const Settings& current) {
  Settings restored = factoryDefaults();
  restored.net = current.net;
  restored.pinHash = current.pinHash;
  save(restored);
  return restored;
}

void SettingsStore::factoryReset() { storage_.clear(); }

}  // namespace aqua
