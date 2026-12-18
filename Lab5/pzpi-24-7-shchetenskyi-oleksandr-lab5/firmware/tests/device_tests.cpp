#include <cmath>
#include <set>

#include "aqua/sha256.hpp"
#include "fakes.hpp"
#include "test.hpp"

using namespace aqua;

namespace {

/// Підставний сервер: ті самі маршрути, що й у справжнього API.
struct FakeServer {
  bool online = true;
  bool failResults = false;
  int unauthorizedStatus = 0;
  std::vector<std::string> queuedCommands;  // JSON-об'єкти команд
  std::vector<std::pair<std::string, bool>> results;
  std::set<std::string> readingIds;
  int readingsReceived = 0;
  int duplicates = 0;
  std::string configJson = R"({"circuitId":"c","minWaterLevelCm":20,"minFlowLpm":10,"maxRunMinutes":240,
    "levelHysteresisCm":3,"filterWindow":3,"dryRunSeconds":10,"currentDeviationPercent":25,
    "baselineCurrentA":2,"commandTtlSeconds":120,"update":null})";
  std::string image = std::string(300, 'F');
  std::string offerVersion;  // порожньо - оновлень немає

  void attach(fake::Http& http) {
    http.handler = [this](const HttpRequest& r) { return handle(r); };
  }

  HttpResponse handle(const HttpRequest& r) {
    if (!online) return {0, "", "немає зв'язку"};
    if (unauthorizedStatus) return {unauthorizedStatus, "", ""};
    const std::string& p = r.path;
    if (r.method == "GET" && p.find("/commands") != std::string::npos) {
      std::string body = "[";
      for (size_t i = 0; i < queuedCommands.size(); i++) body += (i ? "," : "") + queuedCommands[i];
      queuedCommands.clear();
      return {200, body + "]", ""};
    }
    if (r.method == "POST" && p.find("/result") != std::string::npos) {
      if (failResults) return {0, "", "обрив"};
      auto body = json::parse(r.body);
      size_t from = p.find("/commands/") + 10;
      results.emplace_back(p.substr(from, p.find("/result") - from), (*body)["succeeded"].asBool());
      return {200, "{}", ""};
    }
    if (r.method == "POST" && p.find("/telemetry") != std::string::npos) {
      auto body = json::parse(r.body);
      int accepted = 0, dup = 0;
      for (size_t i = 0; i < (*body)["readings"].size(); i++) {
        std::string id = (*body)["readings"][i]["messageId"].asString();
        if (readingIds.insert(id).second) accepted++;
        else dup++;
      }
      readingsReceived += accepted;
      duplicates += dup;
      return {200, "{\"accepted\":" + std::to_string(accepted) + ",\"duplicates\":" + std::to_string(dup) + "}", ""};
    }
    if (p.find("/config") != std::string::npos) {
      std::string body = configJson;
      if (!offerVersion.empty()) {
        auto cfg = json::parse(configJson);
        std::string offer = "\"update\":{\"version\":\"" + offerVersion + "\",\"sizeBytes\":" +
                            std::to_string(image.size()) + ",\"sha256\":\"" + sha256Hex(image) + "\"}";
        size_t at = body.find("\"update\":null");
        body.replace(at, 13, offer);
      }
      return {200, body, ""};
    }
    if (p.find("/firmware/") != std::string::npos) return {200, image, ""};
    return {404, "", ""};
  }
};

std::string command(const std::string& id, const std::string& mode, const std::string& expires = "2030-01-01T00:00:00+00:00") {
  return "{\"id\":\"" + id + "\",\"mode\":\"" + mode + "\",\"status\":\"Accepted\",\"expiresAt\":\"" + expires + "\"}";
}

struct Fixture {
  fake::Rig rig;
  FakeServer server;
  std::unique_ptr<Device> device;

  explicit Fixture(PowerMode mode = PowerMode::Normal, bool provision = true) {
    if (provision) rig.provision(mode);
    server.attach(rig.http);
    restart();
  }

  void restart() {
    device = std::make_unique<Device>(rig.hw);
    device->boot();
  }

  void run(int seconds) {
    for (int i = 0; i < seconds * 4 && device->exitRequest().kind == ExitRequest::Kind::None; i++) {
      rig.clock.advance(250);
      device->step();
    }
  }
};

}  // namespace

TEST(boot_keeps_pump_off_until_start_checks_pass) {
  Fixture f;
  f.rig.pump.current = Mode::Circulation;  // стан виходу після збою живлення
  f.restart();
  CHECK(f.rig.pump.mode() == Mode::Off);
  CHECK(!f.device->ready());

  f.server.queuedCommands.push_back(command("c1", "Circulation"));
  f.run(1);
  CHECK(f.rig.pump.mode() == Mode::Off);  // команди ще не опитуються
  f.run(5);
  CHECK(f.device->ready());
  CHECK(f.rig.pump.mode() == Mode::Circulation);
}

TEST(telemetry_is_delivered_in_batches_without_duplicates) {
  Fixture f;
  f.run(30);
  CHECK(f.server.readingsReceived >= 20);
  CHECK_EQ(f.server.duplicates, 0);
  CHECK(f.rig.http.count("/telemetry") <= 7);  // пакетами, а не по одному запису
  CHECK(f.device->buffered() < 6);
}

TEST(readings_are_not_lost_during_network_outage) {
  Fixture f;
  f.run(10);
  f.server.online = false;
  f.run(60);
  size_t buffered = f.device->buffered();
  CHECK(buffered >= 55);
  int attempts = f.rig.http.count("/");
  CHECK(attempts < 40);  // затримка наростає, пристрій не «довбе» сервер

  f.server.online = true;
  f.run(120);
  CHECK(f.device->buffered() < 8);
  CHECK_EQ(f.server.duplicates, 0);
  CHECK(f.server.readingsReceived >= 68);
}

TEST(start_command_runs_pump_and_reports_result) {
  Fixture f;
  f.run(6);
  f.server.queuedCommands.push_back(command("c1", "Circulation"));
  f.run(3);
  CHECK(f.rig.pump.mode() == Mode::Circulation);
  CHECK_EQ(f.server.results.size(), size_t{1});
  CHECK(f.server.results[0].second);
}

TEST(start_is_refused_when_water_level_is_low) {
  Fixture f;
  f.rig.sensors.sample.levelCm = 21;  // нижче мінімум + гістерезис
  f.run(6);
  f.server.queuedCommands.push_back(command("c1", "Fountain"));
  f.run(3);
  CHECK(f.rig.pump.mode() == Mode::Off);
  CHECK_EQ(f.server.results.size(), size_t{1});
  CHECK(!f.server.results[0].second);
}

TEST(expired_command_is_not_executed) {
  Fixture f;
  f.run(6);
  f.server.queuedCommands.push_back(command("c1", "Circulation", "2020-01-01T00:00:00+00:00"));
  f.run(3);
  CHECK(f.rig.pump.mode() == Mode::Off);
  CHECK(!f.server.results.at(0).second);
}

TEST(redelivered_command_is_executed_once) {
  Fixture f;
  f.run(6);
  f.server.queuedCommands.push_back(command("c1", "Circulation"));
  f.run(3);
  f.server.queuedCommands.push_back(command("c2", "Off"));
  f.run(3);
  CHECK(f.rig.pump.mode() == Mode::Off);
  f.server.queuedCommands.push_back(command("c1", "Circulation"));  // повторна видача
  f.run(3);
  CHECK(f.rig.pump.mode() == Mode::Off);
  CHECK_EQ(f.server.results.size(), size_t{2});
}

TEST(unreported_result_is_sent_after_connection_returns_even_after_reboot) {
  Fixture f;
  f.run(6);
  f.server.failResults = true;
  f.server.queuedCommands.push_back(command("c1", "Circulation"));
  f.run(3);
  CHECK(f.rig.pump.mode() == Mode::Circulation);
  CHECK(f.server.results.empty());

  f.restart();  // перезапуск до того, як результат дійшов
  f.server.failResults = false;
  f.run(80);
  CHECK_EQ(f.server.results.size(), size_t{1});
  CHECK(f.server.results[0].second);
}

TEST(dry_run_stops_pump_locally_without_network) {
  Fixture f;
  f.run(6);
  f.server.queuedCommands.push_back(command("c1", "Circulation"));
  f.run(3);
  CHECK(f.rig.pump.mode() == Mode::Circulation);

  f.rig.wifi.up = false;
  f.rig.wifi.canConnect = false;
  f.rig.sensors.sample.flowLpm = 0;  // потік зник
  f.run(20);
  CHECK(f.rig.pump.mode() == Mode::Off);
  CHECK(f.device->fault() == Fault::DryRun);
}

TEST(latched_fault_and_buffer_survive_restart) {
  Fixture f;
  f.run(6);
  f.server.queuedCommands.push_back(command("c1", "Circulation"));
  f.run(3);
  f.rig.sensors.sample.flowLpm = 0;
  f.server.online = false;
  f.run(25);
  CHECK(f.device->fault() == Fault::DryRun);
  size_t buffered = f.device->buffered();
  CHECK(buffered > 10);

  f.rig.sensors.sample.flowLpm = 40;
  f.restart();
  CHECK(f.device->fault() == Fault::DryRun);
  CHECK(f.rig.pump.mode() == Mode::Off);
  CHECK(f.device->buffered() > 0);

  f.server.online = true;
  f.run(6);
  f.server.queuedCommands.push_back(command("c2", "Circulation"));
  f.run(4);
  CHECK(f.rig.pump.mode() == Mode::Off);  // запуск заборонено блокуванням
  CHECK(!f.server.results.back().second);

  CHECK(f.device->console("unlock 000000") == "налаштування розблоковано");
  CHECK_EQ(f.device->console("clear-fault"), std::string("блокування знято"));
  f.server.queuedCommands.push_back(command("c3", "Circulation"));
  f.run(4);
  CHECK(f.rig.pump.mode() == Mode::Circulation);
}

TEST(sensor_spike_does_not_stop_pump) {
  Fixture f;
  f.run(6);
  f.server.queuedCommands.push_back(command("c1", "Circulation"));
  f.run(3);
  f.rig.sensors.sample.levelCm = 0;  // одиничний викид датчика рівня
  f.run(1);
  f.rig.sensors.sample.levelCm = 60;
  f.run(5);
  CHECK(f.rig.pump.mode() == Mode::Circulation);
}

TEST(emergency_button_stops_pump_and_needs_manual_reset) {
  Fixture f;
  f.run(6);
  f.server.queuedCommands.push_back(command("c1", "Circulation"));
  f.run(3);
  f.rig.button.down = true;
  f.run(2);
  CHECK(f.rig.pump.mode() == Mode::Off);
  f.rig.button.down = false;
  f.server.queuedCommands.push_back(command("c2", "Circulation"));
  f.run(4);
  CHECK(f.rig.pump.mode() == Mode::Off);
  f.device->console("unlock 000000");
  CHECK_EQ(f.device->console("clear-fault"), std::string("блокування знято"));
}

TEST(server_config_updates_and_persists_thresholds) {
  Fixture f;
  f.server.configJson = R"({"circuitId":"c","minWaterLevelCm":35,"minFlowLpm":15,"maxRunMinutes":60,
    "levelHysteresisCm":5,"filterWindow":5,"dryRunSeconds":6,"currentDeviationPercent":20,
    "baselineCurrentA":2.4,"commandTtlSeconds":90,"update":null})";
  f.run(3);
  CHECK_EQ(f.device->settings().limits.minLevelCm, 35.0);
  CHECK_EQ(f.device->settings().limits.filterWindow, 5);

  f.restart();  // після перезапуску пороги беруться зі сховища, ще до зв'язку із сервером
  CHECK_EQ(f.device->settings().limits.minLevelCm, 35.0);
}

TEST(invalid_server_config_is_ignored) {
  Fixture f;
  f.server.configJson = R"({"circuitId":"c","minWaterLevelCm":-1,"minFlowLpm":15,"maxRunMinutes":60,
    "update":null})";
  f.run(3);
  CHECK_EQ(f.device->settings().limits.minLevelCm, 20.0);
  CHECK(f.rig.logger.contains("налаштування сервера відхилено"));
}

TEST(sleep_mode_sleeps_after_one_exchange_cycle) {
  Fixture f(PowerMode::Sleep);
  f.run(30);
  CHECK(f.device->exitRequest().kind == ExitRequest::Kind::DeepSleep);
  CHECK_EQ(f.rig.power.sleptMs, int64_t{60000});
  CHECK(f.server.readingsReceived >= 2);
  CHECK_EQ(f.device->buffered(), size_t{0});
}

TEST(sleep_mode_stays_awake_while_pump_runs) {
  Fixture f(PowerMode::Normal);
  f.run(6);
  f.server.queuedCommands.push_back(command("c1", "Circulation"));
  f.run(3);
  f.device->console("unlock 000000");
  f.device->console("power sleep");
  f.run(40);
  CHECK(f.device->exitRequest().kind == ExitRequest::Kind::None);
  CHECK(f.rig.pump.mode() == Mode::Circulation);
}

TEST(sleep_mode_gives_up_when_server_is_unreachable) {
  Fixture f(PowerMode::Sleep);
  f.server.online = false;
  f.run(90);
  CHECK(f.device->exitRequest().kind == ExitRequest::Kind::DeepSleep);
  CHECK(f.rig.storage.read("telemetry.log").has_value());  // дані збережено до наступного пробудження
}

TEST(offered_firmware_is_installed_and_device_reboots) {
  Fixture f;
  f.server.offerVersion = "1.1.0";
  f.run(3);
  CHECK(f.rig.updater.finished);
  CHECK(f.rig.power.rebooted);
  CHECK(f.device->exitRequest().kind == ExitRequest::Kind::Reboot);
}

TEST(firmware_update_waits_while_pump_runs) {
  Fixture f;
  f.run(6);
  f.server.queuedCommands.push_back(command("c1", "Circulation"));
  f.run(3);
  f.server.offerVersion = "1.1.0";
  f.run(40);
  CHECK(!f.rig.updater.began);
  f.server.queuedCommands.push_back(command("c2", "Off"));
  f.run(40);
  CHECK(f.rig.updater.finished);
}

TEST(auto_update_can_be_disabled_but_manual_update_works) {
  Fixture f;
  f.device->console("unlock 000000");
  f.device->console("autoupdate off");
  f.server.offerVersion = "1.1.0";
  f.run(3);
  CHECK(!f.rig.updater.began);
  CHECK(f.device->console("update check").find("1.1.0") != std::string::npos);
  f.device->console("update apply");
  CHECK(f.rig.updater.finished);
}

TEST(failed_self_test_rolls_back_and_version_is_not_retried) {
  Fixture f;
  f.rig.updater.pending = true;
  f.rig.updater.selfTestResult = false;
  f.rig.updater.version = "1.1.0";
  f.restart();
  CHECK(f.rig.updater.rolledBack);
  CHECK(f.rig.power.rebooted);

  // після відкату сервер знову пропонує ту саму версію
  Fixture g;
  g.rig.storage.files = f.rig.storage.files;
  g.server.offerVersion = "1.1.0";
  g.run(3);
  CHECK(!g.rig.updater.began);
}

TEST(new_firmware_is_confirmed_after_server_contact) {
  Fixture f;
  f.rig.updater.pending = true;
  f.restart();
  CHECK(!f.rig.updater.confirmed);
  f.run(3);
  CHECK(f.rig.updater.confirmed);
}

TEST(unconfirmed_firmware_rolls_back_after_timeout) {
  Fixture f;
  f.rig.updater.pending = true;
  f.restart();
  f.server.online = false;
  f.run(310);
  CHECK(f.rig.updater.rolledBack);
}

TEST(console_requires_pin_and_locks_out_after_failures) {
  Fixture f;
  CHECK_EQ(f.device->console("wifi x y"), std::string("потрібен unlock <pin>"));
  CHECK(f.device->console("status").find("версія") != std::string::npos);
  for (int i = 0; i < 4; i++) CHECK_EQ(f.device->console("unlock 111111"), std::string("невірний PIN"));
  CHECK(f.device->console("unlock 111111").find("заблоковано") != std::string::npos);
  CHECK_EQ(f.device->console("unlock 000000"), std::string("забагато спроб, зачекайте"));
  f.rig.clock.advance(61000);
  CHECK_EQ(f.device->console("unlock 000000"), std::string("налаштування розблоковано"));
}

TEST(console_changes_settings_validates_and_persists) {
  Fixture f;
  f.device->console("unlock 000000");
  CHECK_EQ(f.device->console("interval report 20"), std::string("інтервал збережено"));
  CHECK(f.device->console("interval report 0").find("відхилено") != std::string::npos);
  CHECK(f.device->console("buffer 5").find("відхилено") != std::string::npos);
  CHECK_EQ(f.device->console("power eco"), std::string("режим живлення: eco"));
  CHECK(f.device->console("pin 12").find("PIN") != std::string::npos);
  f.device->console("pin 654321");

  f.restart();
  CHECK_EQ(f.device->settings().run.reportIntervalS, 20);
  CHECK(f.device->settings().run.power == PowerMode::Eco);
  CHECK_EQ(f.device->console("unlock 000000"), std::string("невірний PIN"));
  CHECK_EQ(f.device->console("unlock 654321"), std::string("налаштування розблоковано"));
}

TEST(wifi_change_reconnects_with_new_network) {
  Fixture f;
  f.device->console("unlock 000000");
  f.device->console("wifi newpool newpass");
  CHECK(!f.rig.wifi.up);
  f.run(3);
  CHECK(f.rig.wifi.up);
  CHECK_EQ(f.device->settings().net.ssid, std::string("newpool"));
}

TEST(defaults_restore_operational_values_but_keep_identity) {
  Fixture f;
  f.device->console("unlock 000000");
  f.device->console("interval sample 9");
  f.device->console("power sleep");
  f.device->console("defaults");
  CHECK_EQ(f.device->settings().run.sampleIntervalS, 5);
  CHECK(f.device->settings().run.power == PowerMode::Normal);
  CHECK_EQ(f.device->settings().net.deviceKey, std::string("device-key"));
  CHECK_EQ(f.device->settings().net.ssid, std::string("pool"));
}

TEST(factory_reset_needs_confirmation_and_wipes_everything) {
  Fixture f;
  f.device->console("unlock 000000");
  CHECK(f.device->console("factory-reset").find("confirm") != std::string::npos);
  CHECK(!f.rig.power.rebooted);
  f.device->console("factory-reset confirm");
  CHECK(f.rig.power.rebooted);
  CHECK(f.rig.storage.files.empty());
  f.restart();
  CHECK_EQ(f.device->settings().net.deviceKey, std::string(""));
}

TEST(reboot_command_stops_pump_and_requests_restart) {
  Fixture f;
  f.run(6);
  f.server.queuedCommands.push_back(command("c1", "Circulation"));
  f.run(3);
  f.device->console("unlock 000000");
  f.device->console("reboot");
  CHECK(f.rig.pump.mode() == Mode::Off);
  CHECK(f.rig.power.rebooted);
}

TEST(unprovisioned_device_still_protects_and_stays_offline) {
  Fixture f(PowerMode::Normal, false);
  f.run(20);
  CHECK_EQ(f.rig.http.requests.size(), size_t{0});
  CHECK(f.device->ready());
  CHECK(f.rig.logger.contains("мережу або ключ не задано"));
}

TEST(rejected_key_backs_off_instead_of_hammering_server) {
  Fixture f;
  f.server.unauthorizedStatus = 401;
  f.run(120);
  CHECK(f.rig.http.requests.size() < 25);
  CHECK(!f.device->serverReachable());
}

TEST(unplausible_sensor_values_are_not_sent) {
  Fixture f;
  f.run(6);
  f.rig.sensors.sample.levelCm = 5000;  // поза діапазоном датчика
  size_t before = f.device->buffered();
  f.run(3);
  f.rig.sensors.sample.levelCm = 60;
  CHECK(f.device->buffered() <= before + 1);
  CHECK(f.server.duplicates == 0);
}

TEST(emergency_button_stops_pump_within_one_step_even_with_slow_sampling) {
  Fixture f;
  f.device->console("unlock 000000");
  f.device->console("interval sample 30");   // вимірювання рідкі, а кнопка має діяти одразу
  f.run(100);
  f.server.queuedCommands.push_back(command("c1", "Circulation"));
  f.run(4);
  CHECK(f.rig.pump.mode() == Mode::Circulation);

  f.rig.button.down = true;
  f.rig.clock.advance(250);
  f.device->step();   // один крок головного циклу
  CHECK(f.rig.pump.mode() == Mode::Off);
  CHECK(f.device->fault() == Fault::EmergencyStop);
}

TEST(service_window_opens_ble_then_closes_and_console_works_over_it) {
  Fixture f;
  f.run(1);
  CHECK(f.rig.channel.on);   // вікно після запуску відкрите
  f.rig.channel.incoming.push_back("status");
  f.run(1);
  CHECK(f.rig.channel.sent.size() == size_t{1});
  CHECK(f.rig.channel.sent[0].find("версія") != std::string::npos);

  f.run(620);                // 600 с вікно минуло
  CHECK(!f.rig.channel.on);
  f.device->console("unlock 000000");
  f.device->console("ble on");
  f.run(1);
  CHECK(f.rig.channel.on);
  f.device->console("ble off");
  f.run(1);
  CHECK(!f.rig.channel.on);
}

TEST(ble_changes_need_pin_like_the_uart_console) {
  Fixture f;
  f.run(1);
  f.rig.channel.incoming.push_back("wifi hacker pass");
  f.run(1);
  CHECK_EQ(f.rig.channel.sent.back(), std::string("потрібен unlock <pin>"));
  CHECK_EQ(f.device->settings().net.ssid, std::string("pool"));
}

TEST(device_does_not_sleep_while_ble_client_is_connected) {
  Fixture f(PowerMode::Sleep);
  f.rig.channel.client = true;
  f.run(40);
  CHECK(f.device->exitRequest().kind == ExitRequest::Kind::None);
  f.rig.channel.client = false;
  f.run(20);
  CHECK(f.device->exitRequest().kind == ExitRequest::Kind::DeepSleep);
}

TEST(local_limits_override_server_until_returned_to_server) {
  Fixture f;
  f.device->console("unlock 000000");
  CHECK(f.device->console("limit minlevel 33").find("поріг збережено") != std::string::npos);
  CHECK(f.device->console("limit minflow abc").find("використання") != std::string::npos);
  f.run(35);   // повз період запиту налаштувань: сервер каже minWaterLevelCm = 20
  CHECK_EQ(f.device->settings().limits.minLevelCm, 33.0);

  f.restart();
  CHECK_EQ(f.device->settings().limits.minLevelCm, 33.0);
  f.device->console("unlock 000000");
  f.device->console("limit server");
  f.run(5);
  CHECK_EQ(f.device->settings().limits.minLevelCm, 20.0);
}

TEST(invalid_local_limit_is_rejected) {
  Fixture f;
  f.device->console("unlock 000000");
  CHECK(f.device->console("limit dryrun 0").find("відхилено") != std::string::npos);
  CHECK(f.device->console("limit nothing 5").find("невідомий") != std::string::npos);
}

TEST(calibration_stores_median_of_healthy_pump_current) {
  Fixture f;
  f.run(6);
  f.device->console("unlock 000000");
  CHECK(f.device->console("calibrate").find("неможливе") != std::string::npos);   // помпа стоїть
  f.server.queuedCommands.push_back(command("c1", "Circulation"));
  f.run(4);
  f.rig.sensors.sample.currentA = 2.5;
  f.run(5);
  CHECK(f.device->console("calibrate").find("розпочато") != std::string::npos);
  f.run(15);
  CHECK(std::abs(f.device->settings().limits.baselineCurrentA - 2.5) < 0.2);
}

TEST(diagnostics_shows_raw_sensors_and_server_state) {
  Fixture f;
  f.run(8);
  std::string text = f.device->console("diag");
  CHECK(text.find("датчики (сирий вимір)") != std::string::npos);
  CHECK(text.find("відповідають") != std::string::npos);
  CHECK(text.find("сервер: доступний") != std::string::npos);
  f.rig.sensors.sample.valid = false;
  CHECK(f.device->console("diag").find("НЕ відповідають") != std::string::npos);
}
