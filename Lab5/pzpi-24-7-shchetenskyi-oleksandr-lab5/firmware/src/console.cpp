#include "aqua/console.hpp"

#include <cctype>
#include <cstdlib>
#include <sstream>

#include "aqua/sha256.hpp"

namespace aqua {
namespace {

constexpr int kMaxAttempts = 5;
constexpr int64_t kLockoutMs = 60000;

std::vector<std::string> split(const std::string& line) {
  std::vector<std::string> words;
  std::istringstream stream(line);
  std::string word;
  while (stream >> word) words.push_back(word);
  return words;
}

bool toInt(const std::string& text, int& out) {
  char* end = nullptr;
  long value = std::strtol(text.c_str(), &end, 10);
  if (text.empty() || *end != '\0' || value < -1000000 || value > 1000000) return false;
  out = static_cast<int>(value);
  return true;
}

bool validPin(const std::string& pin) {
  if (pin.size() < 6 || pin.size() > 12) return false;
  for (char c : pin) {
    if (!std::isdigit(static_cast<unsigned char>(c))) return false;
  }
  return true;
}

const char* kHelp =
    "Читання (без розблокування):\n"
    "  status                      стан пристрою\n"
    "  show                        поточні налаштування\n"
    "  diag                        діагностика датчиків, зв'язку та пам'яті\n"
    "  ble status                  стан BLE-каналу\n"
    "  log                         останні події\n"
    "  unlock <pin> | lock         розблокувати / заблокувати налаштування\n"
    "Зміна (після unlock):\n"
    "  wifi <ssid> [пароль]        мережа Wi-Fi\n"
    "  server <хост> <порт> [tls]  адреса сервера\n"
    "  key <ключ пристрою>         ключ доступу до API\n"
    "  interval sample|report|poll|config|sleep <с>\n"
    "  power normal|eco|sleep      режим енергоспоживання\n"
    "  buffer <кількість>          місткість буфера показів\n"
    "  autoupdate on|off           автоматичне оновлення прошивки\n"
    "  update check|apply          перевірити / встановити оновлення\n"
    "  pin <новий>                 змінити PIN (6-12 цифр)\n"
    "  limit <назва> <значення>    пороги захисту на місці (minlevel, minflow, hysteresis,\n"
    "                              maxrun, dryrun, maxcurrent); limit server - знову від сервера\n"
    "  calibrate                   відкалібрувати струм справної помпи (помпа має працювати)\n"
    "  ble on|off                  відкрити / закрити BLE-канал\n"
    "  clear-fault                 зняти блокування захисту\n"
    "  stop                        зупинити помпу\n"
    "  defaults                    відновити параметри за замовчуванням\n"
    "  factory-reset confirm       повне скидання, включно з мережею та ключем\n"
    "  reboot                      перезавантажити пристрій";

std::string mask(const std::string& secret) {
  return secret.empty() ? "(не задано)" : "******";
}

}  // namespace

std::string ServiceConsole::execute(const std::string& line) {
  std::vector<std::string> words = split(line);
  if (words.empty()) return "";
  const std::string& command = words[0];

  if (command == "help") return kHelp;
  if (command == "status") return host_.statusText();
  if (command == "log") return host_.eventLog();
  if (command == "diag") return host_.diagnostics();
  if (command == "ble" && words.size() == 2 && words[1] == "status") return host_.bleStatus();
  if (command == "show") {
    const Settings& s = host_.settings();
    std::ostringstream out;
    out << "wifi: " << (s.net.ssid.empty() ? "(не задано)" : s.net.ssid) << " / пароль "
        << mask(s.net.password) << "\nсервер: " << (s.net.useTls ? "https://" : "http://")
        << s.net.serverHost << ":" << s.net.serverPort << "\nключ пристрою: " << mask(s.net.deviceKey)
        << "\nінтервали, с: вимір " << s.run.sampleIntervalS << ", передавання " << s.run.reportIntervalS
        << ", опитування " << s.run.pollIntervalS << ", налаштування " << s.run.configIntervalS
        << ", сон " << s.run.sleepIntervalS << "\nживлення: " << toString(s.run.power)
        << "\nбуфер: " << s.run.bufferCapacity << " записів, пакет " << s.run.batchSize
        << "\nавтооновлення: " << (s.run.autoUpdate ? "увімкнено" : "вимкнено")
        << "\nпороги: мін. рівень " << s.limits.minLevelCm << " см, мін. потік " << s.limits.minFlowLpm
        << " л/хв, суха робота " << s.limits.dryRunSeconds << " с, макс. струм " << s.limits.maxCurrentA
        << " А";
    return out.str();
  }

  if (command == "lock") {
    unlocked_ = false;
    return "налаштування заблоковано";
  }
  if (command == "unlock") {
    int64_t now = clock_.monotonicMs();
    if (now < lockedUntilMs_) return "забагато спроб, зачекайте";
    if (words.size() != 2) return "використання: unlock <pin>";
    if (sha256Hex(words[1]) == host_.settings().pinHash) {
      unlocked_ = true;
      failedAttempts_ = 0;
      return "налаштування розблоковано";
    }
    if (++failedAttempts_ >= kMaxAttempts) {
      lockedUntilMs_ = now + kLockoutMs;
      failedAttempts_ = 0;
      return "невірний PIN; введення заблоковано на 60 с";
    }
    return "невірний PIN";
  }

  static const char* const kChanging[] = {"wifi", "server", "key", "interval", "power", "buffer",
                                         "autoupdate", "update", "pin", "clear-fault", "stop", "limit",
                                         "calibrate", "ble",
                                         "defaults", "factory-reset", "reboot"};
  for (const char* name : kChanging) {
    if (command == name) {
      if (!unlocked_) return "потрібен unlock <pin>";
      return mutating(words);
    }
  }
  return "невідома команда; help - перелік команд";
}

std::string ServiceConsole::mutating(const std::vector<std::string>& w) {
  const std::string& command = w[0];
  Settings s = host_.settings();
  std::string error;

  auto commit = [&](const std::string& done) -> std::string {
    if (!host_.applySettings(s, error)) return "відхилено: " + error;
    return done;
  };

  if (command == "wifi") {
    if (w.size() < 2 || w.size() > 3) return "використання: wifi <ssid> [пароль]";
    s.net.ssid = w[1];
    s.net.password = w.size() == 3 ? w[2] : "";
    return commit("мережу збережено, виконується підключення");
  }
  if (command == "server") {
    int port;
    if (w.size() < 3 || w.size() > 4 || !toInt(w[2], port) || port < 1 || port > 65535) {
      return "використання: server <хост> <порт> [tls]";
    }
    s.net.serverHost = w[1];
    s.net.serverPort = static_cast<uint16_t>(port);
    s.net.useTls = w.size() == 4 && w[3] == "tls";
    return commit("адресу сервера збережено");
  }
  if (command == "key") {
    if (w.size() != 2) return "використання: key <ключ>";
    s.net.deviceKey = w[1];
    return commit("ключ пристрою збережено");
  }
  if (command == "interval") {
    int seconds;
    if (w.size() != 3 || !toInt(w[2], seconds)) return "використання: interval <вид> <секунди>";
    if (w[1] == "sample") s.run.sampleIntervalS = seconds;
    else if (w[1] == "report") s.run.reportIntervalS = seconds;
    else if (w[1] == "poll") s.run.pollIntervalS = seconds;
    else if (w[1] == "config") s.run.configIntervalS = seconds;
    else if (w[1] == "sleep") s.run.sleepIntervalS = seconds;
    else return "вид: sample, report, poll, config або sleep";
    return commit("інтервал збережено");
  }
  if (command == "power") {
    auto mode = w.size() == 2 ? parsePowerMode(w[1]) : std::nullopt;
    if (!mode) return "використання: power normal|eco|sleep";
    s.run.power = *mode;
    return commit(std::string("режим живлення: ") + toString(*mode));
  }
  if (command == "buffer") {
    int size;
    if (w.size() != 2 || !toInt(w[1], size)) return "використання: buffer <кількість>";
    s.run.bufferCapacity = size;
    return commit("місткість буфера збережено");
  }
  if (command == "autoupdate") {
    if (w.size() != 2 || (w[1] != "on" && w[1] != "off")) return "використання: autoupdate on|off";
    s.run.autoUpdate = w[1] == "on";
    return commit(s.run.autoUpdate ? "автооновлення увімкнено" : "автооновлення вимкнено");
  }
  if (command == "update") {
    if (w.size() != 2 || (w[1] != "check" && w[1] != "apply")) return "використання: update check|apply";
    return host_.updateCommand(w[1] == "apply");
  }
  if (command == "pin") {
    if (w.size() != 2 || !validPin(w[1])) return "PIN має містити від 6 до 12 цифр";
    s.pinHash = sha256Hex(w[1]);
    return commit("PIN змінено");
  }
  if (command == "limit") {
    if (w.size() == 2 && w[1] == "server") {
      s.localLimits = false;
      return commit("пороги знову задає сервер");
    }
    char* end = nullptr;
    double value = w.size() == 3 ? std::strtod(w[2].c_str(), &end) : 0;
    if (w.size() != 3 || end == w[2].c_str() || *end != '\0') {
      return "використання: limit <minlevel|minflow|hysteresis|maxrun|dryrun|maxcurrent> <значення> | limit server";
    }
    Thresholds& t = s.limits;
    if (w[1] == "minlevel") t.minLevelCm = value;
    else if (w[1] == "minflow") t.minFlowLpm = value;
    else if (w[1] == "hysteresis") t.hysteresisCm = value;
    else if (w[1] == "maxrun") t.maxRunMinutes = static_cast<int>(value);
    else if (w[1] == "dryrun") t.dryRunSeconds = static_cast<int>(value);
    else if (w[1] == "maxcurrent") t.maxCurrentA = value;
    else return "невідомий поріг: " + w[1];
    s.localLimits = true;
    return commit("поріг збережено; сервер його не перезаписує, доки не виконано limit server");
  }
  if (command == "calibrate") {
    std::string why;
    return host_.startCalibration(why) ? "калібрування розпочато, результат у журналі подій (log)"
                                        : "калібрування неможливе: " + why;
  }
  if (command == "ble") {
    if (w.size() != 2 || (w[1] != "on" && w[1] != "off")) return "використання: ble on|off|status";
    host_.setBle(w[1] == "on");
    return w[1] == "on" ? "BLE-канал відкрито" : "BLE-канал закрито";
  }
  if (command == "clear-fault") {
    std::string why;
    return host_.clearFault(why) ? "блокування знято" : "не знято: " + why;
  }
  if (command == "stop") {
    host_.stopPump();
    return "помпу зупинено";
  }
  if (command == "defaults") {
    host_.restoreDefaults();
    return "відновлено параметри за замовчуванням (мережу та ключ збережено)";
  }
  if (command == "factory-reset") {
    if (w.size() != 2 || w[1] != "confirm") return "для скидання виконайте: factory-reset confirm";
    host_.factoryReset();
    return "виконано повне скидання, пристрій перезавантажується";
  }
  host_.requestReboot();
  return "перезавантаження";
}

}  // namespace aqua
