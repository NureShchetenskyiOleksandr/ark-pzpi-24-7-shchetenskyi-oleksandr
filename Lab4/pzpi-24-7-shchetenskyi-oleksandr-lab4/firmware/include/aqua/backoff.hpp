// Експоненційна затримка повторів: не навантажує сервер і мережу під час збою.
#pragma once

#include <algorithm>
#include <cstdint>

namespace aqua {

class Backoff {
 public:
  Backoff(int64_t initialMs = 1000, int64_t maxMs = 60000)
      : initialMs_(initialMs), maxMs_(maxMs), currentMs_(initialMs) {}

  bool ready(int64_t nowMs) const { return nowMs >= notBeforeMs_; }

  /// Реєструє невдачу; jitterMs розпорошує повтори багатьох пристроїв у часі.
  void failure(int64_t nowMs, int64_t jitterMs = 0) {
    notBeforeMs_ = nowMs + currentMs_ + jitterMs;
    currentMs_ = std::min(currentMs_ * 2, maxMs_);
    failures_++;
  }

  void success() {
    currentMs_ = initialMs_;
    notBeforeMs_ = 0;
    failures_ = 0;
  }

  int failures() const { return failures_; }
  int64_t nextDelayMs() const { return currentMs_; }

 private:
  int64_t initialMs_;
  int64_t maxMs_;
  int64_t currentMs_;
  int64_t notBeforeMs_ = 0;
  int failures_ = 0;
};

}  // namespace aqua
