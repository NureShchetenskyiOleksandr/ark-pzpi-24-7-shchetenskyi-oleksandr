// Керування енергоспоживанням: розклад робіт залежить від режиму живлення.
#pragma once

#include <cstdint>

#include "settings.hpp"

namespace aqua {

struct Schedule {
  int64_t sampleMs;
  int64_t reportMs;
  int64_t pollMs;
  int64_t configMs;
  /// Чи можна після циклу обміну вимкнути радіомодуль і перейти в глибокий сон.
  bool deepSleepAllowed;
  int64_t sleepMs;
};

/// Помпа, що працює, завжди потребує частих вимірів і зв'язку: захист не можна «присипляти».
Schedule planSchedule(const RuntimeSettings& run, bool pumpRunning, bool faultActive);

}  // namespace aqua
