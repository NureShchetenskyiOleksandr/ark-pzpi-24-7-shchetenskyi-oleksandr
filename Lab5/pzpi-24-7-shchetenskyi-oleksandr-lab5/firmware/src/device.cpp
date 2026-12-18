#include "aqua/device.hpp"

#include <algorithm>
#include <cmath>
#include <sstream>

#include "aqua/timeutil.hpp"

namespace aqua {
namespace {

constexpr int64_t kFlushIntervalMs = 60000;
constexpr int64_t kConfirmTimeoutMs = 300000;
constexpr int kReadyAfterSamples = 3;
constexpr int kMaxBatchesPerStep = 5;
constexpr size_t kMaxEvents = 30;
constexpr const char* kRejectedFile = "ota_rejected";

bool plausible(const Sample& s) {
  return s.valid && std::isfinite(s.levelCm) && std::isfinite(s.temperatureC) &&
         std::isfinite(s.flowLpm) && std::isfinite(s.currentA) && s.levelCm >= 0 &&
         s.levelCm <= 1000 && s.temperatureC >= -40 && s.temperatureC <= 100 &&
         s.flowLpm >= 0 && s.flowLpm <= 10000 && s.currentA >= 0 && s.currentA <= 100;
}

std::string seconds(int64_t ms) { return std::to_string(ms / 1000) + " с"; }

}  // namespace

Device::Device(Hardware& hw)
    : hw_(hw),
      store_(hw.storage),
      buffer_(hw.storage, 720),
      journal_(hw.storage),
      safety_(hw.storage, settings_.limits),
      client_(hw.http, hw.logger),
      network_(hw.wifi, hw.random, hw.logger),
      ota_(hw.updater, client_, hw.logger),
      executor_(hw.pump, safety_, journal_, hw.logger),
      console_(*this, hw.clock) {}

void Device::event(LogLevel level, const std::string& text) {
  hw_.logger.log(level, text);
  events_.push_back(std::to_string(hw_.clock.monotonicMs() / 1000) + " с: " + text);
  if (events_.size() > kMaxEvents) events_.erase(events_.begin());
}

void Device::applyDerivedSettings() {
  hw_.http.setServer(settings_.net.serverHost, settings_.net.serverPort, settings_.net.useTls);
  client_.setKey(settings_.net.deviceKey);
  network_.configure(settings_.net);
  buffer_.setCapacity(static_cast<size_t>(settings_.run.bufferCapacity));
  if (settings_.limits.filterWindow != pipelineWindow_) {
    pipelineWindow_ = settings_.limits.filterWindow;
    size_t window = static_cast<size_t>(pipelineWindow_);
    level_ = SignalPipeline(window);
    temperature_ = SignalPipeline(window);
    flow_ = SignalPipeline(window);
    current_ = SignalPipeline(window);
  }
}

void Device::boot() {
  // Безпечний стан передує всьому: після перезапуску помпа вимкнена.
  hw_.pump.apply(Mode::Off);

  bool defaults = false;
  settings_ = store_.load(&defaults);
  pipelineWindow_ = 0;
  applyDerivedSettings();
  buffer_.load();
  journal_.load();
  safety_.load();
  bootMs_ = hw_.clock.monotonicMs();

  event(LogLevel::Info, "запуск, версія " + hw_.updater.runningVersion() +
                            ", помпу вимкнено до завершення перевірок");
  if (defaults) event(LogLevel::Warn, "збережених налаштувань немає, застосовано заводські");
  if (safety_.latched() != Fault::None) {
    event(LogLevel::Warn, std::string("відновлено блокування: ") + toString(safety_.latched()));
  }

  if (hw_.updater.bootPending()) {
    if (!hw_.updater.selfTest()) {
      hw_.storage.write(kRejectedFile, hw_.updater.runningVersion());
      event(LogLevel::Error, "самоперевірка нової прошивки не пройдена, відкат");
      hw_.updater.rollback();
      exit_ = {ExitRequest::Kind::Reboot, 0};
      hw_.power.reboot();
      return;
    }
    pendingConfirm_ = true;
    event(LogLevel::Info, "нова прошивка пройшла самоперевірку, чекаємо підтвердження сервером");
  }
}

void Device::stopForSafety(const std::string& reason) {
  if (!isRunning(hw_.pump.mode())) return;
  hw_.pump.apply(Mode::Off);
  safety_.pumpStopped();
  event(LogLevel::Warn, "захист: помпу зупинено - " + reason);
  buffer_.flush();  // покази навколо аварії мають пережити можливе вимкнення живлення
}

void Device::takeSample(int64_t now) {
  Sample raw = hw_.sensors.read();
  raw.valid = plausible(raw);

  filteredFresh_ = false;
  if (raw.valid) {
    filtered_.levelCm = level_.add(raw.levelCm);
    filtered_.temperatureC = temperature_.add(raw.temperatureC);
    filtered_.flowLpm = flow_.add(raw.flowLpm);
    filtered_.currentA = current_.add(raw.currentA);
    filtered_.valid = true;
    filteredFresh_ = true;
    if (!ready_ && ++goodSamples_ >= kReadyAfterSamples) {
      ready_ = true;
      event(LogLevel::Info, "перевірки після запуску пройдено, керування помпою дозволено");
    }
  } else {
    goodSamples_ = 0;
    filtered_.valid = false;
  }

  if (calibrating_) collectCalibration();

  SafetyInput input;
  input.nowMs = now;
  input.sample = raw.valid ? filtered_ : raw;
  input.pumpRunning = isRunning(hw_.pump.mode());
  input.buttonPressed = hw_.button.pressed();
  Fault before = safety_.latched();
  SafetyVerdict verdict = safety_.evaluate(input);
  if (verdict.stopPump) stopForSafety(verdict.reason);
  if (before == Fault::None && safety_.latched() != Fault::None) {
    event(LogLevel::Error, std::string("встановлено блокування: ") + toString(safety_.latched()));
  }

  if (filteredFresh_ && ready_) {
    Reading reading;
    reading.messageId = newUuid(hw_.random);
    reading.recordedAtMs = hw_.clock.unixMs();
    reading.levelCm = filtered_.levelCm;
    reading.temperatureC = filtered_.temperatureC;
    reading.flowLpm = filtered_.flowLpm;
    reading.currentA = filtered_.currentA;
    buffer_.push(reading);
  }
}

void Device::noteOutcome(Outcome outcome, int64_t now) {
  switch (outcome) {
    case Outcome::Ok:
      if (!serverReachable_) event(LogLevel::Info, "зв'язок із сервером відновлено");
      serverReachable_ = true;
      serverBackoff_.success();
      break;
    case Outcome::NetworkError:
    case Outcome::ServerError:
    case Outcome::Unauthorized:
      if (serverReachable_ || serverBackoff_.failures() == 0) {
        event(LogLevel::Warn, "сервер недоступний: " + client_.lastError());
      }
      serverReachable_ = false;
      serverBackoff_.failure(now, hw_.random.next() % 500);
      break;
    case Outcome::Rejected:
      break;  // запит відхилено за змістом, зв'язок справний
  }
}

void Device::reportResults(int64_t now) {
  for (const CommandRecord& entry : journal_.unreported()) {
    Outcome outcome = client_.reportResult(entry.id, entry.succeeded, entry.reason);
    noteOutcome(outcome, now);
    // 409: сервер уже має результат цієї команди, повторювати не потрібно.
    if (outcome == Outcome::Ok || outcome == Outcome::Rejected) journal_.markReported(entry.id);
    if (outcome != Outcome::Ok && outcome != Outcome::Rejected) return;
  }
}

void Device::pollCommands(int64_t now) {
  lastPoll_ = now;
  std::vector<RemoteCommand> commands;
  Outcome outcome = client_.fetchCommands(commands);
  noteOutcome(outcome, now);
  if (outcome != Outcome::Ok) return;
  cyclePolled_ = true;
  for (const RemoteCommand& command : commands) {
    executor_.execute(command, filtered_, now, hw_.clock.unixMs());
  }
  reportResults(now);
}

void Device::reportTelemetry(int64_t now) {
  lastReport_ = now;
  if (!clockLooksSynchronized(hw_.clock.unixMs())) {
    if (!clockWarned_) event(LogLevel::Warn, "час не синхронізовано, передавання показів відкладено");
    clockWarned_ = true;
    return;
  }
  clockWarned_ = false;

  for (int i = 0; i < kMaxBatchesPerStep && buffer_.size() > 0; i++) {
    std::vector<Reading> batch = buffer_.peek(static_cast<size_t>(settings_.run.batchSize));
    int accepted = 0, duplicates = 0;
    Outcome outcome = client_.sendTelemetry(batch, accepted, duplicates);
    noteOutcome(outcome, now);
    if (outcome == Outcome::Ok) {
      buffer_.drop(batch.size());  // повтор уже прийнятих записів сервер відкидає сам
      continue;
    }
    if (outcome == Outcome::Rejected) {
      event(LogLevel::Error, "сервер відхилив пакет показів, " + std::to_string(batch.size()) +
                                 " записів відкинуто");
      buffer_.drop(batch.size());
      continue;
    }
    return;
  }
  cycleReported_ = true;
  buffer_.flush();
}

std::string Device::installOffer(const DeviceConfig& config, bool manual) {
  if (!config.hasOffer) return "оновлень немає";
  if (!manual && !settings_.run.autoUpdate) return "автооновлення вимкнено";
  if (isRunning(hw_.pump.mode())) return "оновлення відкладено: помпа працює";
  if (safety_.latched() != Fault::None) return "оновлення відкладено: активне блокування";
  if (auto rejected = hw_.storage.read(kRejectedFile); rejected && *rejected == config.offer.version) {
    return "версію " + config.offer.version + " раніше відхилено після невдалого запуску";
  }
  OtaResult result = ota_.install(config.offer);
  if (result.status == OtaStatus::Installed) {
    event(LogLevel::Info, result.message);
    buffer_.flush();
    exit_ = {ExitRequest::Kind::Reboot, 0};
    hw_.power.reboot();
  } else {
    event(result.status == OtaStatus::Failed ? LogLevel::Error : LogLevel::Info,
          "оновлення: " + result.message);
  }
  return result.message;
}

void Device::refreshConfig(int64_t now) {
  lastConfig_ = now;
  DeviceConfig config;
  Outcome outcome = client_.fetchConfig(hw_.updater.runningVersion(), config);
  noteOutcome(outcome, now);
  if (outcome != Outcome::Ok) return;

  if (pendingConfirm_) {
    hw_.updater.confirm();
    pendingConfirm_ = false;
    event(LogLevel::Info, "сервер підтвердив роботу нової прошивки " + hw_.updater.runningVersion());
  }

  if (!settings_.localLimits) {
    Thresholds limits = settings_.limits;
    std::string error;
    if (!applyServerConfig(config.raw, limits, error)) {
      event(LogLevel::Error, "налаштування сервера відхилено: " + error);
    } else if (!(limits == settings_.limits)) {
      settings_.limits = limits;
      applyDerivedSettings();
      store_.save(settings_);
      event(LogLevel::Info, "отримано нові налаштування контуру: мін. рівень " +
                                json::number(limits.minLevelCm) + " см, мін. потік " +
                                json::number(limits.minFlowLpm) + " л/хв");
    }
  }
  installOffer(config, false);
}

void Device::checkSleep(int64_t now) {
  Schedule plan = planSchedule(settings_.run, isRunning(hw_.pump.mode()),
                               safety_.latched() != Fault::None);
  if (!plan.deepSleepAllowed || !ready_ || pendingConfirm_ || !network_.provisioned()) return;
  if (hw_.service.connected()) return;  // технік працює з пристроєм через BLE

  bool cycleDone = cycleReported_ && cyclePolled_ && buffer_.size() == 0;
  bool gaveUp = now - bootMs_ > 60000;  // сервер недоступний: дані лишаються в буфері
  if (!cycleDone && !gaveUp) return;

  buffer_.flush();
  event(LogLevel::Info, "глибокий сон на " + seconds(plan.sleepMs));
  exit_ = {ExitRequest::Kind::DeepSleep, plan.sleepMs};
  hw_.power.deepSleep(plan.sleepMs);
}

void Device::step() {
  if (exit_.kind != ExitRequest::Kind::None) return;
  int64_t now = hw_.clock.monotonicMs();

  bool running = isRunning(hw_.pump.mode());
  Schedule plan = planSchedule(settings_.run, running, safety_.latched() != Fault::None);

  // Кнопка зупинки опитується в кожному кроці, а не лише під час вимірювання датчиків.
  checkButton(now);

  // Захист працює завжди, незалежно від мережі та сервера.
  if (now - lastSample_ >= plan.sampleMs) {
    lastSample_ = now;
    takeSample(now);
  }

  if (pendingConfirm_ && now - bootMs_ > kConfirmTimeoutMs) {
    hw_.storage.write(kRejectedFile, hw_.updater.runningVersion());
    event(LogLevel::Error, "сервер не підтвердив нову прошивку, відкат");
    hw_.updater.rollback();
    exit_ = {ExitRequest::Kind::Reboot, 0};
    hw_.power.reboot();
    return;
  }

  bool provisioned = network_.provisioned() && !settings_.net.deviceKey.empty();
  if (!provisioned) {
    if (!provisionWarned_) {
      event(LogLevel::Warn, "мережу або ключ не задано: працює лише локальний захист");
    }
    provisionWarned_ = true;
  } else {
    provisionWarned_ = false;
    bool online = network_.update(now);
    if (online && serverBackoff_.ready(now)) {
      if (journal_.unreported().size() > 0) reportResults(now);
      if (ready_ && now - lastPoll_ >= plan.pollMs && serverBackoff_.ready(now)) pollCommands(now);
      bool full = buffer_.size() >= static_cast<size_t>(settings_.run.batchSize);
      if ((now - lastReport_ >= plan.reportMs || full) && serverBackoff_.ready(now)) reportTelemetry(now);
      if (now - lastConfig_ >= plan.configMs && serverBackoff_.ready(now)) refreshConfig(now);
    }
  }

  serviceChannel(now);

  if (buffer_.dirty() && now - lastFlush_ >= kFlushIntervalMs) {
    buffer_.flush();
    lastFlush_ = now;
  }
  if (exit_.kind == ExitRequest::Kind::None) checkSleep(now);
}

bool Device::applySettings(const Settings& updated, std::string& error) {
  std::vector<std::string> problems = validate(updated);
  if (!problems.empty()) {
    error = problems.front();
    return false;
  }
  bool networkChanged = updated.net.ssid != settings_.net.ssid ||
                        updated.net.password != settings_.net.password;
  Settings merged = updated;
  // Порогові значення задає сервер, якщо технік не встановив власні (limit у сервісному режимі).
  if (!merged.localLimits) merged.limits = settings_.limits;
  if (settings_.localLimits && !merged.localLimits) lastConfig_ = kNever;  // повернення до сервера
  if (!store_.save(merged)) {
    error = "не вдалося записати налаштування";
    return false;
  }
  settings_ = merged;
  applyDerivedSettings();
  if (networkChanged) network_.reconnect();
  serverBackoff_.success();
  return true;
}

std::string Device::statusText() {
  int64_t now = hw_.clock.monotonicMs();
  std::ostringstream out;
  out << "версія: " << hw_.updater.runningVersion() << "\nпрацює: " << seconds(now - bootMs_)
      << "\nготовність: " << (ready_ ? "так" : "виконуються перевірки після запуску")
      << "\nпомпа: " << toString(hw_.pump.mode()) << "\nблокування: " << toString(safety_.latched())
      << "\nWi-Fi/сервер: "
      << (!network_.provisioned() ? "не налаштовано"
          : !network_.connected() ? "Wi-Fi недоступний"
          : serverReachable_ ? "зв'язок є" : "сервер недоступний")
      << "\nживлення: " << toString(settings_.run.power) << "\nвиміри (відфільтровані): рівень "
      << json::number(filtered_.levelCm, 1) << " см, потік " << json::number(filtered_.flowLpm, 1)
      << " л/хв, струм " << json::number(filtered_.currentA, 2) << " А, температура "
      << json::number(filtered_.temperatureC, 1) << " °C\nбуфер: " << buffer_.size() << " записів";
  if (buffer_.discarded() > 0) out << " (втрачено " << buffer_.discarded() << ")";
  if (pendingConfirm_) out << "\nпрошивка очікує підтвердження сервером";
  return out.str();
}

std::string Device::eventLog() {
  std::string text;
  for (const std::string& line : events_) text += line + "\n";
  return text.empty() ? "подій немає" : text.substr(0, text.size() - 1);
}

bool Device::clearFault(std::string& why) {
  bool cleared = safety_.clearLatched(hw_.button.pressed(), why);
  if (cleared) event(LogLevel::Info, "блокування знято сервісною консоллю");
  return cleared;
}

void Device::stopPump() {
  hw_.pump.apply(Mode::Off);
  safety_.pumpStopped();
  event(LogLevel::Info, "помпу зупинено сервісною консоллю");
}

void Device::restoreDefaults() {
  settings_ = store_.restoreOperationalDefaults(settings_);
  pipelineWindow_ = 0;
  applyDerivedSettings();
  lastConfig_ = kNever;  // пороги контуру буде запитано в сервера одразу
  event(LogLevel::Warn, "відновлено параметри за замовчуванням");
}

void Device::factoryReset() {
  hw_.pump.apply(Mode::Off);
  store_.factoryReset();
  event(LogLevel::Warn, "виконано повне скидання");
  exit_ = {ExitRequest::Kind::Reboot, 0};
  hw_.power.reboot();
}

void Device::requestReboot() {
  hw_.pump.apply(Mode::Off);
  buffer_.flush();
  exit_ = {ExitRequest::Kind::Reboot, 0};
  hw_.power.reboot();
}

std::string Device::updateCommand(bool apply) {
  if (!network_.provisioned() || settings_.net.deviceKey.empty()) return "мережу або ключ не задано";
  DeviceConfig config;
  Outcome outcome = client_.fetchConfig(hw_.updater.runningVersion(), config);
  noteOutcome(outcome, hw_.clock.monotonicMs());
  if (outcome != Outcome::Ok) return "сервер недоступний: " + client_.lastError();
  if (!config.hasOffer) return "оновлень немає, версія " + hw_.updater.runningVersion();
  if (!apply) {
    return "доступна версія " + config.offer.version + " (" + std::to_string(config.offer.size) + " байт)";
  }
  return installOffer(config, true);
}

void Device::checkButton(int64_t now) {
  if (!hw_.button.pressed() || safety_.latched() == Fault::EmergencyStop) return;
  SafetyInput input;
  input.nowMs = now;
  input.sample = filtered_;
  input.pumpRunning = isRunning(hw_.pump.mode());
  input.buttonPressed = true;
  SafetyVerdict verdict = safety_.evaluate(input);
  if (verdict.stopPump) stopForSafety(verdict.reason);
  event(LogLevel::Error, "натиснуто кнопку аварійної зупинки");
  buffer_.flush();
}

void Device::serviceChannel(int64_t now) {
  bool windowOpen = settings_.run.bleWindowS > 0 &&
                    now - bootMs_ < int64_t{settings_.run.bleWindowS} * 1000;
  bool wanted = !bleOff_ && (bleForced_ || windowOpen || !network_.provisioned());
  if (wanted != hw_.service.enabled()) {
    hw_.service.setEnabled(wanted);
    event(LogLevel::Info, wanted ? "BLE-канал сервісного режиму відкрито" : "BLE-канал сервісного режиму закрито");
  }
  if (!hw_.service.enabled()) return;
  std::string line;
  while (hw_.service.readLine(line)) hw_.service.write(console_.execute(line));
}

void Device::setBle(bool on) {
  bleForced_ = on;
  bleOff_ = !on;
}

std::string Device::bleStatus() {
  std::ostringstream out;
  out << "BLE: " << (hw_.service.enabled() ? "відкрито" : "закрито")
      << (hw_.service.connected() ? ", клієнта підключено" : "") << "; вікно після запуску "
      << settings_.run.bleWindowS << " с";
  return out.str();
}

bool Device::startCalibration(std::string& why) {
  if (!isRunning(hw_.pump.mode())) {
    why = "помпа не працює";
    return false;
  }
  if (!filtered_.valid || filtered_.flowLpm < settings_.limits.minFlowLpm) {
    why = "немає достатнього потоку води";
    return false;
  }
  calibrating_ = true;
  calibrationSamples_.clear();
  event(LogLevel::Info, "калібрування струму розпочато");
  return true;
}

void Device::collectCalibration() {
  constexpr size_t kNeeded = 10;
  if (!isRunning(hw_.pump.mode())) {
    calibrating_ = false;
    event(LogLevel::Warn, "калібрування скасовано: помпа зупинилась");
    return;
  }
  if (!filtered_.valid || filtered_.flowLpm < settings_.limits.minFlowLpm) return;
  calibrationSamples_.push_back(filtered_.currentA);
  if (calibrationSamples_.size() < kNeeded) return;

  std::sort(calibrationSamples_.begin(), calibrationSamples_.end());
  double median = calibrationSamples_[calibrationSamples_.size() / 2];
  calibrating_ = false;
  settings_.limits.baselineCurrentA = median;
  store_.save(settings_);
  event(LogLevel::Info, "калібрування завершено: базовий струм " + json::number(median, 2) + " А");
}

std::string Device::diagnostics() {
  Sample raw = hw_.sensors.read();
  std::ostringstream out;
  out << "датчики (сирий вимір): рівень " << json::number(raw.levelCm, 1) << " см, температура "
      << json::number(raw.temperatureC, 1) << " °C, потік " << json::number(raw.flowLpm, 1)
      << " л/хв, струм " << json::number(raw.currentA, 2) << " А, "
      << (raw.valid ? "відповідають" : "НЕ відповідають")
      << "\nпомпа: " << toString(hw_.pump.mode()) << ", блокування: " << toString(safety_.latched())
      << "\nбуфер: " << buffer_.size() << " з " << settings_.run.bufferCapacity << ", втрачено "
      << buffer_.discarded() << "\nсервер: "
      << (serverReachable_ ? "доступний" : "недоступний") << ", останній код " << client_.lastStatus()
      << (client_.lastError().empty() ? "" : ", помилка: " + client_.lastError())
      << "\nпороги (" << (settings_.localLimits ? "задані на місці" : "від сервера") << "): мін. рівень "
      << json::number(settings_.limits.minLevelCm) << " см, мін. потік "
      << json::number(settings_.limits.minFlowLpm) << " л/хв, суха робота "
      << settings_.limits.dryRunSeconds << " с, макс. час " << settings_.limits.maxRunMinutes
      << " хв, макс. струм " << json::number(settings_.limits.maxCurrentA) << " А, базовий струм "
      << (settings_.limits.baselineCurrentA > 0 ? json::number(settings_.limits.baselineCurrentA, 2) + " А" : "не відкалібровано")
      << "\nверсія: " << hw_.updater.runningVersion() << ", живлення: " << toString(settings_.run.power)
      << "\n" << bleStatus();
  return out.str();
}

}  // namespace aqua
