#include "aqua/server_client.hpp"

#include <algorithm>
#include <cctype>
#include <cmath>

#include "aqua/timeutil.hpp"

namespace aqua {
namespace {

constexpr const char* kApi = "/api/v1/device";

double clamp(double value, double low, double high) {
  if (!std::isfinite(value)) return low;
  return std::min(std::max(value, low), high);
}

std::string safeVersion(const std::string& version) {
  std::string clean;
  for (char c : version) {
    if (std::isdigit(static_cast<unsigned char>(c)) || c == '.') clean += c;
  }
  return clean;
}

}  // namespace

const char* toString(Outcome outcome) {
  switch (outcome) {
    case Outcome::Ok: return "Ok";
    case Outcome::NetworkError: return "NetworkError";
    case Outcome::Unauthorized: return "Unauthorized";
    case Outcome::Rejected: return "Rejected";
    case Outcome::ServerError: return "ServerError";
  }
  return "Ok";
}

HttpResponse ServerClient::call(const std::string& method, const std::string& path,
                                const std::string& body, const BodySink& sink) {
  HttpRequest request;
  request.method = method;
  request.path = path;
  request.headers = {{"X-Device-Key", key_}, {"Accept", "application/json"}};
  if (!body.empty()) {
    request.headers.emplace_back("Content-Type", "application/json");
    request.body = body;
  }
  HttpResponse response = http_.send(request, sink);
  lastStatus_ = response.status;
  lastError_ = response.status == 0 ? response.error : "";
  return response;
}

Outcome ServerClient::classify(const HttpResponse& response) {
  if (response.status == 0) return Outcome::NetworkError;
  if (response.ok()) return Outcome::Ok;
  if (response.status == 401) {
    lastError_ = "ключ пристрою не прийнято";
    return Outcome::Unauthorized;
  }
  if (response.status >= 500) {
    lastError_ = "помилка сервера " + std::to_string(response.status);
    return Outcome::ServerError;
  }
  lastError_ = "запит відхилено: " + std::to_string(response.status);
  return Outcome::Rejected;
}

Outcome ServerClient::fetchCommands(std::vector<RemoteCommand>& commands) {
  commands.clear();
  HttpResponse response = call("GET", std::string(kApi) + "/commands");
  Outcome outcome = classify(response);
  if (outcome != Outcome::Ok) return outcome;

  auto parsed = json::parse(response.body);
  if (!parsed || !parsed->isArray()) {
    lastError_ = "некоректна відповідь на запит команд";
    return Outcome::Rejected;
  }
  for (size_t i = 0; i < parsed->size(); i++) {
    const json::Value& item = (*parsed)[i];
    auto mode = parseMode(item["mode"].asString());
    std::string id = item["id"].asString();
    if (!mode || id.empty()) {
      logger_.log(LogLevel::Warn, "команду з невідомим режимом пропущено");
      continue;
    }
    RemoteCommand command;
    command.id = id;
    command.mode = *mode;
    if (auto expires = parseIso8601(item["expiresAt"].asString())) command.expiresAtMs = *expires;
    commands.push_back(command);
  }
  return Outcome::Ok;
}

Outcome ServerClient::reportResult(const std::string& id, bool succeeded,
                                   const std::string& reason) {
  std::string body = std::string("{\"succeeded\":") + (succeeded ? "true" : "false");
  if (!succeeded) body += ",\"reason\":" + json::quote(reason.substr(0, 190));
  body += "}";
  return classify(call("POST", std::string(kApi) + "/commands/" + id + "/result", body));
}

std::string ServerClient::telemetryBody(const std::vector<Reading>& batch) {
  std::string body = "{\"readings\":[";
  for (size_t i = 0; i < batch.size(); i++) {
    const Reading& r = batch[i];
    if (i > 0) body += ",";
    // Межі збігаються з перевірками на сервері: один хибний запис не повинен блокувати пакет.
    body += "{\"messageId\":" + json::quote(r.messageId) +
            ",\"recordedAt\":" + json::quote(formatIso8601(r.recordedAtMs)) +
            ",\"waterLevelCm\":" + json::number(clamp(r.levelCm, 0, 1000)) +
            ",\"temperatureC\":" + json::number(clamp(r.temperatureC, -40, 100)) +
            ",\"flowLpm\":" + json::number(clamp(r.flowLpm, 0, 10000)) +
            ",\"pumpCurrentA\":" + json::number(clamp(r.currentA, 0, 100)) + "}";
  }
  return body + "]}";
}

Outcome ServerClient::sendTelemetry(const std::vector<Reading>& batch, int& accepted,
                                    int& duplicates) {
  accepted = duplicates = 0;
  HttpResponse response = call("POST", std::string(kApi) + "/telemetry", telemetryBody(batch));
  Outcome outcome = classify(response);
  if (outcome == Outcome::Ok) {
    auto parsed = json::parse(response.body);
    if (parsed) {
      accepted = static_cast<int>((*parsed)["accepted"].asNumber());
      duplicates = static_cast<int>((*parsed)["duplicates"].asNumber());
    }
  }
  return outcome;
}

Outcome ServerClient::fetchConfig(const std::string& firmwareVersion, DeviceConfig& config) {
  std::string path = std::string(kApi) + "/config";
  if (!safeVersion(firmwareVersion).empty()) path += "?firmwareVersion=" + safeVersion(firmwareVersion);
  HttpResponse response = call("GET", path);
  Outcome outcome = classify(response);
  if (outcome != Outcome::Ok) return outcome;

  auto parsed = json::parse(response.body);
  if (!parsed || !parsed->isObject()) {
    lastError_ = "некоректна відповідь на запит налаштувань";
    return Outcome::Rejected;
  }
  config.raw = *parsed;
  const json::Value& update = config.raw["update"];
  config.hasOffer = update.isObject() && !update["version"].asString().empty();
  if (config.hasOffer) {
    config.offer.version = update["version"].asString();
    config.offer.size = static_cast<size_t>(update["sizeBytes"].asNumber());
    config.offer.sha256 = update["sha256"].asString();
  }
  return Outcome::Ok;
}

Outcome ServerClient::downloadFirmware(const std::string& version, const BodySink& sink) {
  HttpResponse response =
      call("GET", std::string(kApi) + "/firmware/" + safeVersion(version), "", sink);
  return classify(response);
}

}  // namespace aqua
