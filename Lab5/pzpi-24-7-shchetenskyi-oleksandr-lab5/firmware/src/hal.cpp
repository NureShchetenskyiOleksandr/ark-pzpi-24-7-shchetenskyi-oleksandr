#include "aqua/hal.hpp"

namespace aqua {

const char* toString(Mode mode) {
  switch (mode) {
    case Mode::Off: return "Off";
    case Mode::Circulation: return "Circulation";
    case Mode::Fountain: return "Fountain";
    case Mode::Service: return "Service";
    case Mode::EmergencyStop: return "EmergencyStop";
  }
  return "Off";
}

std::optional<Mode> parseMode(const std::string& text) {
  for (Mode mode : {Mode::Off, Mode::Circulation, Mode::Fountain, Mode::Service,
                    Mode::EmergencyStop}) {
    if (text == toString(mode)) return mode;
  }
  return std::nullopt;
}

}  // namespace aqua
