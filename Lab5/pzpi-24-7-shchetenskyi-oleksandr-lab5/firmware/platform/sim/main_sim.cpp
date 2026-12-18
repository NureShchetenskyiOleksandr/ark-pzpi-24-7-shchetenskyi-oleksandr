// Симулятор IoT-клієнта: той самий код пристрою, але з моделлю басейну замість апаратури.
//
//   aqua_sim [--data каталог] [--version 1.0.0]
//
// Рядки зі стандартного вводу: "sim ..." керують моделлю, решта - сервісна консоль.

#include <cstdio>
#include <cstring>
#include <deque>
#include <iostream>
#include <mutex>
#include <string>
#include <thread>

#include "aqua/device.hpp"
#include "sim_hal.hpp"

#ifndef AQUA_FW_VERSION
#define AQUA_FW_VERSION "1.0.0"
#endif

namespace {

std::mutex inputMutex;
std::deque<std::string> inputLines;

void readInput() {
  std::string line;
  while (std::getline(std::cin, line)) {
    std::lock_guard<std::mutex> lock(inputMutex);
    inputLines.push_back(line);
  }
}

bool nextLine(std::string& line) {
  std::lock_guard<std::mutex> lock(inputMutex);
  if (inputLines.empty()) return false;
  line = inputLines.front();
  inputLines.pop_front();
  return true;
}

}  // namespace

int main(int argc, char** argv) {
  std::string dataDirectory = "./aqua_data";
  std::string version = AQUA_FW_VERSION;
  for (int i = 1; i + 1 < argc; i += 2) {
    if (std::strcmp(argv[i], "--data") == 0) dataDirectory = argv[i + 1];
    else if (std::strcmp(argv[i], "--version") == 0) version = argv[i + 1];
  }
  setvbuf(stdout, nullptr, _IOLBF, 0);

  sim::SystemClock clock;
  sim::SystemRandom random;
  sim::ConsoleLogger logger(clock);
  sim::FileStorage storage(dataDirectory);
  sim::PosixHttp http;
  sim::Plant plant;
  sim::SimPower power;
  sim::SimUpdater updater(storage, version);
  sim::NullServiceChannel service;
  aqua::Hardware hw{clock, random, logger, plant, plant, plant, storage, http, plant, power, updater, service};

  std::thread(readInput).detach();
  std::puts("IoT-клієнт AquaContour (симулятор). Введіть help для переліку команд, sim для моделі.");

  while (true) {
    power.reset();
    plant.disconnect();  // після перезапуску радіомодуль підключається заново
    aqua::Device device(hw);
    device.boot();

    int64_t last = clock.monotonicMs();
    while (device.exitRequest().kind == aqua::ExitRequest::Kind::None) {
      std::string line;
      while (nextLine(line)) {
        std::string reply = line.rfind("sim", 0) == 0 ? plant.inject(line) : device.console(line);
        if (!reply.empty()) std::printf("> %s\n%s\n", line.c_str(), reply.c_str());
      }
      device.step();
      clock.sleepMs(100);
      int64_t now = clock.monotonicMs();
      plant.advance(static_cast<double>(now - last) / 1000.0);
      last = now;
    }

    if (device.exitRequest().kind == aqua::ExitRequest::Kind::DeepSleep) {
      std::printf("[сон] мікроконтролер у глибокому сні на %lld с\n",
                  static_cast<long long>(power.sleepMs() / 1000));
      int64_t until = clock.monotonicMs() + power.sleepMs();
      plant.disconnect();  // радіомодуль вимкнено; модель басейну продовжує жити
      std::deque<std::string> deferred;  // консоль під час сну недоступна: рядки чекають пробудження
      while (clock.monotonicMs() < until) {
        clock.sleepMs(100);
        plant.advance(0.1);
        std::string line;
        while (nextLine(line)) {
          if (line.rfind("sim", 0) == 0) std::printf("> %s\n%s\n", line.c_str(), plant.inject(line).c_str());
          else deferred.push_back(line);
        }
      }
      {
        std::lock_guard<std::mutex> lock(inputMutex);
        inputLines.insert(inputLines.begin(), deferred.begin(), deferred.end());
      }
      std::puts("[сон] пробудження за таймером");
    } else {
      std::puts("[перезавантаження]");
      updater.activateStaged();
      clock.sleepMs(500);
    }
  }
}
