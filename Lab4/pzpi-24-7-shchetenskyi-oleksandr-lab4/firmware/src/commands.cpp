#include "aqua/commands.hpp"

#include "aqua/timeutil.hpp"

namespace aqua {

CommandOutcome CommandExecutor::execute(const RemoteCommand& command, const Sample& latest,
                                        int64_t nowMs, int64_t unixNowMs) {
  if (journal_.contains(command.id)) {
    logger_.log(LogLevel::Warn, "команда " + command.id + " вже оброблена, повтор пропущено");
    return {};
  }

  CommandOutcome outcome;
  outcome.executed = true;

  // Прострочену команду не виконуємо: умови на об'єкті могли змінитися.
  if (command.expiresAtMs >= 0 && clockLooksSynchronized(unixNowMs) &&
      unixNowMs > command.expiresAtMs) {
    outcome.reason = "строк дії команди минув";
  } else if (isRunning(command.mode)) {
    std::string why;
    if (safety_.canStart(latest, why)) {
      pump_.apply(command.mode);
      safety_.pumpStarted(nowMs);
      outcome.succeeded = true;
    } else {
      outcome.reason = "запуск заборонено: " + why;
    }
  } else {
    // Зупинка виконується завжди; віддалена аварійна зупинка не створює локального блокування.
    pump_.apply(command.mode);
    safety_.pumpStopped();
    outcome.succeeded = true;
  }

  logger_.log(outcome.succeeded ? LogLevel::Info : LogLevel::Warn,
              std::string("команда ") + toString(command.mode) + ": " +
                  (outcome.succeeded ? "виконано" : outcome.reason));
  journal_.record({command.id, outcome.succeeded, outcome.reason, false});
  return outcome;
}

}  // namespace aqua
