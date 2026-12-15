// Клієнт REST API сервера: усі запити пристрою (ключ у заголовку X-Device-Key).
#pragma once

#include <string>
#include <vector>

#include "buffer.hpp"
#include "hal.hpp"
#include "json.hpp"

namespace aqua {

enum class Outcome {
  Ok,
  NetworkError,   // з'єднання не встановлено або обірвано
  Unauthorized,   // ключ пристрою не прийнято (401)
  Rejected,       // запит коректний за формою, але відхилений (400, 404, 409)
  ServerError     // помилка сервера (5xx)
};

const char* toString(Outcome outcome);

struct RemoteCommand {
  std::string id;
  Mode mode = Mode::Off;
  int64_t expiresAtMs = -1;  // -1 - строк не вказано
};

struct FirmwareOffer {
  std::string version;
  size_t size = 0;
  std::string sha256;
};

struct DeviceConfig {
  json::Value raw;
  bool hasOffer = false;
  FirmwareOffer offer;
};

class ServerClient {
 public:
  ServerClient(HttpTransport& http, Logger& logger) : http_(http), logger_(logger) {}

  void setKey(const std::string& key) { key_ = key; }
  const std::string& lastError() const { return lastError_; }
  int lastStatus() const { return lastStatus_; }

  Outcome fetchCommands(std::vector<RemoteCommand>& commands);
  Outcome reportResult(const std::string& id, bool succeeded, const std::string& reason);
  Outcome sendTelemetry(const std::vector<Reading>& batch, int& accepted, int& duplicates);
  Outcome fetchConfig(const std::string& firmwareVersion, DeviceConfig& config);
  Outcome downloadFirmware(const std::string& version, const BodySink& sink);

  /// Тіло запиту POST /device/telemetry; окремо, щоб його можна було перевірити тестом.
  static std::string telemetryBody(const std::vector<Reading>& batch);

 private:
  HttpResponse call(const std::string& method, const std::string& path,
                    const std::string& body = "", const BodySink& sink = nullptr);
  Outcome classify(const HttpResponse& response);

  HttpTransport& http_;
  Logger& logger_;
  std::string key_;
  std::string lastError_;
  int lastStatus_ = 0;
};

}  // namespace aqua
