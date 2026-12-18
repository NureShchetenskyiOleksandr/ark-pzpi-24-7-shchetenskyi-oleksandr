// Підставні реалізації апаратного рівня для тестів.
#pragma once

#include <functional>
#include <map>
#include <string>
#include <vector>

#include "aqua/device.hpp"

namespace fake {

using namespace aqua;

struct ManualClock : Clock {
  int64_t mono = 1000;
  int64_t unix = 1797000000000LL;  // 2026-12-11
  int64_t monotonicMs() const override { return mono; }
  int64_t unixMs() const override { return unix; }
  void sleepMs(int64_t ms) override { advance(ms); }
  void advance(int64_t ms) {
    mono += ms;
    unix += ms;
  }
};

struct CountingRandom : Random {
  uint32_t state = 12345;
  uint32_t next() override {
    state = state * 1664525u + 1013904223u;
    return state;
  }
};

struct RecordingLogger : Logger {
  std::vector<std::string> lines;
  void log(LogLevel, const std::string& message) override { lines.push_back(message); }
  bool contains(const std::string& part) const {
    for (const auto& line : lines) {
      if (line.find(part) != std::string::npos) return true;
    }
    return false;
  }
};

struct Sensors : SensorBank {
  Sample sample{60, 24, 40, 2.0, true};
  Sample read() override { return sample; }
};

struct Pump : PumpDriver {
  Mode current = Mode::Off;
  void apply(Mode mode) override { current = mode; }
  Mode mode() const override { return current; }
};

struct Button : EmergencyButton {
  bool down = false;
  bool pressed() override { return down; }
};

struct MemoryStorage : Storage {
  std::map<std::string, std::string> files;
  std::optional<std::string> read(const std::string& name) override {
    auto it = files.find(name);
    if (it == files.end()) return std::nullopt;
    return it->second;
  }
  bool write(const std::string& name, const std::string& content) override {
    files[name] = content;
    return true;
  }
  void remove(const std::string& name) override { files.erase(name); }
  void clear() override { files.clear(); }
};

struct Http : HttpTransport {
  std::function<HttpResponse(const HttpRequest&)> handler;
  std::vector<HttpRequest> requests;
  std::string host;
  void setServer(const std::string& h, uint16_t, bool) override { host = h; }
  HttpResponse send(const HttpRequest& request, const BodySink& sink = nullptr) override {
    requests.push_back(request);
    HttpResponse response = handler ? handler(request) : HttpResponse{};
    if (sink && response.ok()) {
      const auto* data = reinterpret_cast<const uint8_t*>(response.body.data());
      for (size_t at = 0; at < response.body.size(); at += 100) {
        size_t chunk = std::min<size_t>(100, response.body.size() - at);
        if (!sink(data + at, chunk)) return HttpResponse{0, "", "перервано одержувачем"};
      }
      response.body.clear();
    }
    return response;
  }
  int count(const std::string& part) const {
    int n = 0;
    for (const auto& r : requests) {
      if (r.path.find(part) != std::string::npos) n++;
    }
    return n;
  }
};

struct Wifi : WifiLink {
  bool up = true;
  bool canConnect = true;
  int attempts = 0;
  bool connect(const std::string&, const std::string&) override {
    attempts++;
    if (canConnect) up = true;
    return canConnect;
  }
  bool isConnected() override { return up; }
  void disconnect() override { up = false; }
};

struct Power : PowerControl {
  int64_t sleptMs = 0;
  bool rebooted = false;
  void deepSleep(int64_t ms) override { sleptMs = ms; }
  void reboot() override { rebooted = true; }
};

struct Updater : FirmwareUpdater {
  std::string version = "1.0.0";
  std::string staged;
  bool began = false, finished = false, aborted = false, pending = false;
  bool selfTestResult = true, confirmed = false, rolledBack = false;
  size_t expected = 0;
  std::string runningVersion() override { return version; }
  bool begin(size_t size) override {
    began = true;
    expected = size;
    staged.clear();
    return true;
  }
  bool write(const uint8_t* data, size_t size) override {
    staged.append(reinterpret_cast<const char*>(data), size);
    return true;
  }
  bool finish() override {
    finished = staged.size() == expected;
    return finished;
  }
  void abort() override { aborted = true; }
  bool bootPending() override { return pending; }
  bool selfTest() override { return selfTestResult; }
  void confirm() override {
    confirmed = true;
    pending = false;
  }
  void rollback() override { rolledBack = true; }
};

struct Channel : ServiceChannel {
  bool on = false;
  bool client = false;
  std::vector<std::string> incoming;
  std::vector<std::string> sent;
  void setEnabled(bool enabled) override { on = enabled; }
  bool enabled() const override { return on; }
  bool connected() const override { return client; }
  bool readLine(std::string& line) override {
    if (incoming.empty()) return false;
    line = incoming.front();
    incoming.erase(incoming.begin());
    return true;
  }
  void write(const std::string& message) override { sent.push_back(message); }
};

/// Усі підставні пристрої разом із готовим набором Hardware.
struct Rig {
  ManualClock clock;
  CountingRandom random;
  RecordingLogger logger;
  Sensors sensors;
  Pump pump;
  Button button;
  MemoryStorage storage;
  Http http;
  Wifi wifi;
  Power power;
  Updater updater;
  Channel channel;
  Hardware hw{clock,   random, logger, sensors, pump,    button,
              storage, http,   wifi,   power,   updater, channel};

  /// Налаштування, потрібні для зв'язку із сервером.
  void provision(PowerMode mode = PowerMode::Normal) {
    Settings s = factoryDefaults();
    s.net.ssid = "pool";
    s.net.password = "secret";
    s.net.deviceKey = "device-key";
    s.run.sampleIntervalS = 1;
    s.run.reportIntervalS = 5;
    s.run.pollIntervalS = 2;
    s.run.configIntervalS = 30;
    s.run.sleepIntervalS = 60;
    s.run.power = mode;
    storage.write("settings.json", toJson(s));
  }
};

}  // namespace fake
