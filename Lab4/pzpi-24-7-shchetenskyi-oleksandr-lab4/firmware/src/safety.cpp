#include "aqua/safety.hpp"

#include <algorithm>

namespace aqua {
namespace {

constexpr const char* kLatchFile = "latch";
constexpr int64_t kOvercurrentMs = 1000;
constexpr int kInvalidSamplesLimit = 3;

}  // namespace

const char* toString(Fault fault) {
  switch (fault) {
    case Fault::None: return "None";
    case Fault::EmergencyStop: return "EmergencyStop";
    case Fault::DryRun: return "DryRun";
    case Fault::Overcurrent: return "Overcurrent";
    case Fault::SensorFault: return "SensorFault";
  }
  return "None";
}

bool isLatched(Fault fault) {
  return fault == Fault::EmergencyStop || fault == Fault::DryRun || fault == Fault::Overcurrent;
}

void SafetyMonitor::load() {
  latched_ = Fault::None;
  auto text = storage_.read(kLatchFile);
  if (!text) return;
  for (Fault fault : {Fault::EmergencyStop, Fault::DryRun, Fault::Overcurrent}) {
    if (*text == toString(fault)) latched_ = fault;
  }
}

void SafetyMonitor::latch(Fault fault) {
  if (latched_ == Fault::EmergencyStop && fault != Fault::EmergencyStop) return;
  latched_ = fault;
  storage_.write(kLatchFile, toString(fault));
}

SafetyVerdict SafetyMonitor::evaluate(const SafetyInput& in) {
  SafetyVerdict verdict;

  if (in.buttonPressed) {
    latch(Fault::EmergencyStop);
  }
  if (latched_ != Fault::None) {
    verdict.fault = latched_;
    verdict.stopPump = in.pumpRunning;
    verdict.reason = std::string("активне блокування: ") + toString(latched_);
    return verdict;
  }

  if (!in.sample.valid) {
    if (++invalidSamples_ >= kInvalidSamplesLimit) {
      verdict.fault = Fault::SensorFault;
      verdict.stopPump = in.pumpRunning;
      verdict.reason = "датчики не відповідають";
    }
    return verdict;
  }
  invalidSamples_ = 0;

  if (!in.pumpRunning) {
    noFlowSinceMs_ = -1;
    overCurrentSinceMs_ = -1;
    return verdict;
  }

  const Thresholds& limits = *limits_;
  if (in.sample.levelCm < limits.minLevelCm) {
    verdict.stopPump = true;
    verdict.reason = "рівень води нижчий за мінімальний";
    return verdict;
  }
  if (startedAtMs_ >= 0 && in.nowMs - startedAtMs_ > int64_t{limits.maxRunMinutes} * 60000) {
    verdict.stopPump = true;
    verdict.reason = "перевищено максимальний час безперервної роботи";
    return verdict;
  }

  if (in.sample.currentA > limits.maxCurrentA) {
    if (overCurrentSinceMs_ < 0) overCurrentSinceMs_ = in.nowMs;
    if (in.nowMs - overCurrentSinceMs_ >= kOvercurrentMs) {
      latch(Fault::Overcurrent);
      verdict.fault = Fault::Overcurrent;
      verdict.stopPump = true;
      verdict.reason = "струм помпи перевищує допустимий";
      return verdict;
    }
  } else {
    overCurrentSinceMs_ = -1;
  }

  if (in.sample.flowLpm < limits.minFlowLpm) {
    if (noFlowSinceMs_ < 0) noFlowSinceMs_ = std::max(in.nowMs, startedAtMs_);
    if (in.nowMs - noFlowSinceMs_ >= int64_t{limits.dryRunSeconds} * 1000) {
      latch(Fault::DryRun);
      verdict.fault = Fault::DryRun;
      verdict.stopPump = true;
      verdict.reason = "помпа працює без потоку води (сухий хід)";
    }
  } else {
    noFlowSinceMs_ = -1;
  }
  return verdict;
}

bool SafetyMonitor::canStart(const Sample& sample, std::string& why) const {
  if (latched_ != Fault::None) {
    why = std::string("активне блокування: ") + toString(latched_);
    return false;
  }
  if (!sample.valid || invalidSamples_ > 0) {
    why = "датчики не відповідають";
    return false;
  }
  double required = limits_->minLevelCm + limits_->hysteresisCm;
  if (sample.levelCm < required) {
    why = "рівень води замалий для запуску";
    return false;
  }
  return true;
}

void SafetyMonitor::pumpStarted(int64_t nowMs) {
  startedAtMs_ = nowMs;
  noFlowSinceMs_ = -1;
  overCurrentSinceMs_ = -1;
}

void SafetyMonitor::pumpStopped() {
  startedAtMs_ = -1;
  noFlowSinceMs_ = -1;
  overCurrentSinceMs_ = -1;
}

bool SafetyMonitor::clearLatched(bool buttonPressed, std::string& why) {
  if (latched_ == Fault::None) return true;
  if (latched_ == Fault::EmergencyStop && buttonPressed) {
    why = "кнопку аварійної зупинки ще натиснуто";
    return false;
  }
  latched_ = Fault::None;
  storage_.remove(kLatchFile);
  return true;
}

}  // namespace aqua
