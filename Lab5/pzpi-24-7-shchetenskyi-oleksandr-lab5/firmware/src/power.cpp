#include "aqua/power.hpp"

#include <algorithm>

namespace aqua {

Schedule planSchedule(const RuntimeSettings& run, bool pumpRunning, bool faultActive) {
  Schedule plan{int64_t{run.sampleIntervalS} * 1000, int64_t{run.reportIntervalS} * 1000,
                int64_t{run.pollIntervalS} * 1000, int64_t{run.configIntervalS} * 1000, false,
                int64_t{run.sleepIntervalS} * 1000};

  bool idle = !pumpRunning && !faultActive;
  if (!idle) return plan;

  switch (run.power) {
    case PowerMode::Normal:
      break;
    case PowerMode::Eco:
      plan.sampleMs = std::max<int64_t>(plan.sampleMs, 30000);
      plan.reportMs = std::max<int64_t>(plan.reportMs * 4, 120000);
      plan.pollMs = std::max<int64_t>(plan.pollMs * 3, 30000);
      plan.configMs = plan.configMs * 2;
      break;
    case PowerMode::Sleep:
      plan.deepSleepAllowed = true;
      break;
  }
  return plan;
}

}  // namespace aqua
