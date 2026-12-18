// Виконання команд сервера з урахуванням локальних блокувань.
#pragma once

#include "buffer.hpp"
#include "hal.hpp"
#include "safety.hpp"
#include "server_client.hpp"

namespace aqua {

struct CommandOutcome {
  bool executed = false;   // false - команду не виконано повторно (дублікат)
  bool succeeded = false;
  std::string reason;
};

class CommandExecutor {
 public:
  CommandExecutor(PumpDriver& pump, SafetyMonitor& safety, CommandJournal& journal,
                  Logger& logger)
      : pump_(pump), safety_(safety), journal_(journal), logger_(logger) {}

  /// Виконує команду один раз; результат записується в журнал для надсилання серверу.
  CommandOutcome execute(const RemoteCommand& command, const Sample& latest, int64_t nowMs,
                         int64_t unixNowMs);

 private:
  PumpDriver& pump_;
  SafetyMonitor& safety_;
  CommandJournal& journal_;
  Logger& logger_;
};

}  // namespace aqua
