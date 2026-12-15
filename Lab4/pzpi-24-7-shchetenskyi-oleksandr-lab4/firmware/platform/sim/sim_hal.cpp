#include "sim_hal.hpp"

#include <arpa/inet.h>
#include <fcntl.h>
#include <netdb.h>
#include <sys/select.h>
#include <sys/socket.h>
#include <unistd.h>

#include <chrono>
#include <cmath>
#include <cstdio>
#include <cstdlib>
#include <cstring>
#include <fstream>
#include <iostream>
#include <sstream>
#include <thread>

#include "aqua/ota.hpp"

namespace sim {

// ---------- час, журнал ----------

int64_t SystemClock::monotonicMs() const {
  using namespace std::chrono;
  return duration_cast<milliseconds>(steady_clock::now().time_since_epoch()).count();
}

int64_t SystemClock::unixMs() const {
  using namespace std::chrono;
  return duration_cast<milliseconds>(system_clock::now().time_since_epoch()).count();
}

void SystemClock::sleepMs(int64_t ms) { std::this_thread::sleep_for(std::chrono::milliseconds(ms)); }

void ConsoleLogger::log(LogLevel level, const std::string& message) {
  int64_t seconds = (clock_.monotonicMs() - start_) / 1000;
  const char* tag = level == LogLevel::Info ? "INFO " : level == LogLevel::Warn ? "WARN " : "ERROR";
  std::printf("[%02lld:%02lld] %s %s\n", static_cast<long long>(seconds / 60),
              static_cast<long long>(seconds % 60), tag, message.c_str());
  std::fflush(stdout);
}

// ---------- сховище ----------

FileStorage::FileStorage(std::string directory) : directory_(std::move(directory)) {
  std::string command = "mkdir -p '" + directory_ + "'";
  if (std::system(command.c_str()) != 0) std::fprintf(stderr, "не вдалося створити %s\n", directory_.c_str());
}

std::optional<std::string> FileStorage::read(const std::string& name) {
  std::ifstream in(directory_ + "/" + name, std::ios::binary);
  if (!in) return std::nullopt;
  std::ostringstream content;
  content << in.rdbuf();
  return content.str();
}

bool FileStorage::write(const std::string& name, const std::string& content) {
  std::string target = directory_ + "/" + name;
  std::string temp = target + ".tmp";
  {
    std::ofstream out(temp, std::ios::binary | std::ios::trunc);
    if (!out) return false;
    out << content;
    if (!out.good()) return false;
  }
  return std::rename(temp.c_str(), target.c_str()) == 0;
}

void FileStorage::remove(const std::string& name) { std::remove((directory_ + "/" + name).c_str()); }

void FileStorage::clear() {
  std::string command = "find '" + directory_ + "' -maxdepth 1 -type f -delete";
  if (std::system(command.c_str()) != 0) std::fprintf(stderr, "не вдалося очистити сховище\n");
}

// ---------- HTTP ----------

void PosixHttp::setServer(const std::string& host, uint16_t port, bool useTls) {
  host_ = host;
  port_ = port;
  tls_ = useTls;
}

namespace {

bool connectWithTimeout(int fd, const sockaddr* address, socklen_t length, int timeoutMs) {
  int flags = fcntl(fd, F_GETFL, 0);
  fcntl(fd, F_SETFL, flags | O_NONBLOCK);
  int result = connect(fd, address, length);
  if (result != 0 && errno != EINPROGRESS) return false;
  if (result != 0) {
    fd_set writable;
    FD_ZERO(&writable);
    FD_SET(fd, &writable);
    timeval timeout{timeoutMs / 1000, (timeoutMs % 1000) * 1000};
    if (select(fd + 1, nullptr, &writable, nullptr, &timeout) <= 0) return false;
    int error = 0;
    socklen_t size = sizeof error;
    getsockopt(fd, SOL_SOCKET, SO_ERROR, &error, &size);
    if (error != 0) return false;
  }
  fcntl(fd, F_SETFL, flags);
  return true;
}

bool decodeChunked(const std::string& raw, std::string& out) {
  size_t pos = 0;
  while (pos < raw.size()) {
    size_t eol = raw.find("\r\n", pos);
    if (eol == std::string::npos) return false;
    size_t size = std::strtoul(raw.substr(pos, eol - pos).c_str(), nullptr, 16);
    if (size == 0) return true;
    pos = eol + 2;
    if (pos + size > raw.size()) return false;
    out.append(raw, pos, size);
    pos += size + 2;
  }
  return false;
}

}  // namespace

HttpResponse PosixHttp::send(const HttpRequest& request, const BodySink& sink) {
  HttpResponse response;
  if (tls_) {
    response.error = "TLS у симуляторі не підтримується";
    return response;
  }

  addrinfo hints{};
  hints.ai_family = AF_UNSPEC;
  hints.ai_socktype = SOCK_STREAM;
  addrinfo* found = nullptr;
  if (getaddrinfo(host_.c_str(), std::to_string(port_).c_str(), &hints, &found) != 0 || !found) {
    response.error = "адресу сервера не знайдено";
    return response;
  }
  int fd = socket(found->ai_family, SOCK_STREAM, 0);
  if (fd < 0 || !connectWithTimeout(fd, found->ai_addr, found->ai_addrlen, 3000)) {
    response.error = "з'єднання з сервером не встановлено";
    if (fd >= 0) close(fd);
    freeaddrinfo(found);
    return response;
  }
  freeaddrinfo(found);
  timeval timeout{10, 0};
  setsockopt(fd, SOL_SOCKET, SO_RCVTIMEO, &timeout, sizeof timeout);
  setsockopt(fd, SOL_SOCKET, SO_SNDTIMEO, &timeout, sizeof timeout);

  std::ostringstream head;
  head << request.method << " " << request.path << " HTTP/1.1\r\nHost: " << host_ << ":" << port_
       << "\r\nConnection: close\r\nContent-Length: " << request.body.size() << "\r\n";
  for (const auto& header : request.headers) head << header.first << ": " << header.second << "\r\n";
  head << "\r\n" << request.body;
  std::string wire = head.str();
  size_t sent = 0;
  while (sent < wire.size()) {
    ssize_t n = ::send(fd, wire.data() + sent, wire.size() - sent, MSG_NOSIGNAL);
    if (n <= 0) {
      close(fd);
      response.error = "помилка передавання";
      return response;
    }
    sent += static_cast<size_t>(n);
  }

  std::string raw;
  char buffer[4096];
  while (true) {
    ssize_t n = recv(fd, buffer, sizeof buffer, 0);
    if (n < 0) {
      close(fd);
      response.error = "таймаут очікування відповіді";
      return response;
    }
    if (n == 0) break;
    raw.append(buffer, static_cast<size_t>(n));
  }
  close(fd);

  size_t split = raw.find("\r\n\r\n");
  if (split == std::string::npos || raw.compare(0, 5, "HTTP/") != 0) {
    response.error = "некоректна відповідь сервера";
    return response;
  }
  std::string headers = raw.substr(0, split);
  std::string body = raw.substr(split + 4);
  response.status = std::atoi(headers.substr(headers.find(' ') + 1, 3).c_str());

  std::string lower = headers;
  for (char& c : lower) c = static_cast<char>(std::tolower(static_cast<unsigned char>(c)));
  if (lower.find("transfer-encoding: chunked") != std::string::npos) {
    std::string decoded;
    if (!decodeChunked(body, decoded)) {
      response.status = 0;
      response.error = "обірвана відповідь";
      return response;
    }
    body = decoded;
  }

  if (sink && response.ok()) {
    const auto* data = reinterpret_cast<const uint8_t*>(body.data());
    for (size_t at = 0; at < body.size(); at += 1024) {
      if (!sink(data + at, std::min<size_t>(1024, body.size() - at))) {
        response.status = 0;
        response.error = "завантаження перервано";
        return response;
      }
    }
  } else {
    response.body = body;
  }
  return response;
}

// ---------- модель басейну ----------

Plant::Plant() {}

double Plant::noise(double amplitude) {
  if (!noisy_) return 0;
  return std::uniform_real_distribution<double>(-amplitude, amplitude)(rng_);
}

void Plant::apply(Mode mode) {
  if (mode != mode_) {
    std::printf("[помпа] %s -> %s\n", toString(mode_), toString(mode));
    std::fflush(stdout);
  }
  mode_ = mode;
}

bool Plant::connect(const std::string& ssid, const std::string&) {
  if (!wifiUp_ || ssid.empty()) return false;
  connected_ = true;
  return true;
}

void Plant::advance(double dt) {
  bool running = isRunning(mode_);
  double targetFlow = running && !dry_ ? (mode_ == Mode::Fountain ? 55 : 40) : 0;
  flow_ += (targetFlow - flow_) * std::min(1.0, dt / 1.0);
  double targetCurrent = !running ? 0.0 : overcurrent_ ? 9.5 : dry_ ? 1.2 : 2.0;
  current_ += (targetCurrent - current_) * std::min(1.0, dt / 0.5);
  level_ -= leakCmPerMin_ * dt / 60.0;
  if (level_ < 0) level_ = 0;
  temperature_ += (25.0 - temperature_) * dt / 600.0;
}

Sample Plant::read() {
  Sample s;
  if (sensorsDead_) {
    s.valid = false;
    return s;
  }
  s.levelCm = level_ + noise(0.3);
  s.temperatureC = temperature_ + noise(0.1);
  s.flowLpm = std::max(0.0, flow_ + (flow_ > 1 ? noise(0.8) : 0));
  s.currentA = current_ > 0.2 ? std::max(0.0, current_ + noise(0.05)) : 0.0;
  if (spikeOnce_) {
    s.levelCm = 0;
    spikeOnce_ = false;
  }
  return s;
}

std::string Plant::inject(const std::string& line) {
  std::istringstream in(line);
  std::string word, what, arg;
  in >> word >> what >> arg;
  if (what == "dry") {
    dry_ = true;
    return "модель: потік води зник (сухий хід)";
  }
  if (what == "overcurrent") {
    overcurrent_ = true;
    return "модель: перевантаження помпи за струмом";
  }
  if (what == "spike") {
    spikeOnce_ = true;
    return "модель: одиничний викид датчика рівня";
  }
  if (what == "leak") {
    leakCmPerMin_ = arg.empty() ? 6 : std::atof(arg.c_str());
    return "модель: витік води, см/хв = " + std::to_string(leakCmPerMin_);
  }
  if (what == "level") {
    level_ = std::atof(arg.c_str());
    return "модель: рівень води встановлено " + std::to_string(level_);
  }
  if (what == "sensors") {
    sensorsDead_ = arg == "off";
    return sensorsDead_ ? "модель: датчики не відповідають" : "модель: датчики відновлено";
  }
  if (what == "estop") {
    buttonDown_ = arg == "press";
    return buttonDown_ ? "модель: кнопку аварійної зупинки натиснуто" : "модель: кнопку відпущено";
  }
  if (what == "wifi") {
    wifiUp_ = arg != "down";
    if (!wifiUp_) connected_ = false;
    return wifiUp_ ? "модель: Wi-Fi доступний" : "модель: Wi-Fi недоступний";
  }
  if (what == "noise") {
    noisy_ = arg != "off";
    return noisy_ ? "модель: шум датчиків увімкнено" : "модель: шум датчиків вимкнено";
  }
  if (what == "normal") {
    dry_ = overcurrent_ = sensorsDead_ = spikeOnce_ = buttonDown_ = false;
    leakCmPerMin_ = 0;
    wifiUp_ = true;
    return "модель: усі несправності усунено";
  }
  std::ostringstream out;
  out << "модель: рівень " << level_ << " см, потік " << flow_ << " л/хв, струм " << current_
      << " А, помпа " << toString(mode_) << ", Wi-Fi " << (wifiUp_ ? "є" : "немає");
  if (what != "status") out << "\nкоманди: dry, overcurrent, spike, leak [см/хв], level <см>, sensors on|off, "
                               "estop press|release, wifi up|down, noise on|off, normal, status";
  return out.str();
}

// ---------- оновлення прошивки ----------

namespace {
constexpr const char* kRunning = "fw_running";
constexpr const char* kPrevious = "fw_previous";
constexpr const char* kStaged = "fw_staged.bin";
constexpr const char* kState = "fw_state";  // "pending" - щойно запущений образ без підтвердження

std::string versionOf(const std::string& image) {
  // Перший рядок образу: AQUAFW1 version=1.2.3
  size_t at = image.find("version=");
  if (image.compare(0, 8, "AQUAFW1 ") != 0 || at == std::string::npos) return "";
  size_t end = image.find_first_of("\r\n ", at);
  return image.substr(at + 8, end == std::string::npos ? std::string::npos : end - at - 8);
}
}  // namespace

std::string SimUpdater::runningVersion() { return storage_.read(kRunning).value_or(initialVersion_); }

bool SimUpdater::begin(size_t size) {
  staging_.clear();
  expected_ = size;
  return true;
}

bool SimUpdater::write(const uint8_t* data, size_t size) {
  staging_.append(reinterpret_cast<const char*>(data), size);
  return staging_.size() <= expected_;
}

bool SimUpdater::finish() {
  if (staging_.size() != expected_ || versionOf(staging_).empty()) return false;
  return storage_.write(kStaged, staging_);
}

void SimUpdater::abort() { staging_.clear(); }

bool SimUpdater::bootPending() { return storage_.read(kState).value_or("") == "pending"; }

bool SimUpdater::selfTest() {
  // У симуляторі образ із позначкою SELFTEST=FAIL імітує несправну прошивку.
  auto image = storage_.read("fw_running.bin");
  return !(image && image->find("SELFTEST=FAIL") != std::string::npos);
}

void SimUpdater::confirm() { storage_.remove(kState); }

void SimUpdater::rollback() {
  storage_.write(kRunning, storage_.read(kPrevious).value_or(initialVersion_));
  storage_.remove("fw_running.bin");
  storage_.remove(kState);
}

void SimUpdater::activateStaged() {
  auto image = storage_.read(kStaged);
  if (!image) return;
  storage_.write(kPrevious, runningVersion());
  storage_.write(kRunning, versionOf(*image));
  storage_.write("fw_running.bin", *image);
  storage_.write(kState, "pending");
  storage_.remove(kStaged);
}

}  // namespace sim
