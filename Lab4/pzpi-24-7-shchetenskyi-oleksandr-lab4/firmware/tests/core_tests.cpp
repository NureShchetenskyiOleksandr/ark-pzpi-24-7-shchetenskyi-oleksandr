#include <cmath>
#include "aqua/backoff.hpp"
#include "aqua/filters.hpp"
#include "aqua/json.hpp"
#include "aqua/ota.hpp"
#include "aqua/power.hpp"
#include "aqua/sha256.hpp"
#include "aqua/timeutil.hpp"
#include "fakes.hpp"
#include "test.hpp"

using namespace aqua;

// ---------- JSON, SHA-256, час ----------

TEST(json_parses_nested_values_and_escapes) {
  auto v = json::parse(R"({"a":[1,2.5,{"b":"x\n\"yД"}],"c":true,"d":null})");
  CHECK(v.has_value());
  CHECK_EQ((*v)["a"].size(), size_t{3});
  CHECK_EQ((*v)["a"][1].asNumber(), 2.5);
  CHECK_EQ((*v)["a"][2]["b"].asString(), std::string("x\n\"y\xD0\x94"));
  CHECK((*v)["c"].asBool());
  CHECK((*v)["d"].isNull());
  CHECK((*v)["missing"]["deeper"].isNull());
}

TEST(json_rejects_malformed_input) {
  CHECK(!json::parse("{"));
  CHECK(!json::parse("{\"a\":}"));
  CHECK(!json::parse("[1,2,]x"));
  CHECK(!json::parse("{\"a\":1} extra"));
  CHECK(!json::parse(std::string(100, '[')));  // надто глибоке вкладення
}

TEST(json_quote_escapes_control_characters) {
  CHECK_EQ(json::quote("a\"b\\c\n"), std::string("\"a\\\"b\\\\c\\n\""));
  CHECK_EQ(json::number(2.50), std::string("2.5"));
  CHECK_EQ(json::number(3.0), std::string("3"));
  CHECK_EQ(json::number(-0.0001), std::string("0"));
}

TEST(sha256_matches_known_vectors) {
  CHECK_EQ(sha256Hex(""), std::string("e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855"));
  CHECK_EQ(sha256Hex("abc"), std::string("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad"));
  CHECK_EQ(sha256Hex("abcdbcdecdefdefgefghfghighijhijkijkljklmklmnlmnomnopnopq"),
           std::string("248d6a61d20638b8e5c026930c3e6039a33ce45964ff2167f6ecedd419db06c1"));
}

TEST(sha256_streaming_equals_single_pass) {
  std::string data(1000, 'q');
  Sha256 parts;
  for (size_t at = 0; at < data.size(); at += 77) {
    parts.update(reinterpret_cast<const uint8_t*>(data.data()) + at, std::min<size_t>(77, data.size() - at));
  }
  CHECK_EQ(parts.hexDigest(), sha256Hex(data));
}

TEST(time_round_trips_and_handles_offsets) {
  CHECK_EQ(formatIso8601(0), std::string("1970-01-01T00:00:00.000Z"));
  CHECK_EQ(formatIso8601(1797341494123LL), std::string("2026-12-15T13:31:34.123Z"));
  CHECK_EQ(*parseIso8601("2026-12-15T13:31:34.123Z"), 1797341494123LL);
  CHECK_EQ(*parseIso8601("2026-12-15T15:31:34+02:00"), 1797341494000LL);
  CHECK_EQ(*parseIso8601("2026-12-15T13:31:34.1234567+00:00"), 1797341494123LL);
  CHECK(!parseIso8601("not a date"));
  CHECK(!parseIso8601("2026-13-15T13:31:34Z"));
  CHECK_EQ(*parseIso8601("2024-02-29T00:00:00Z"), 1709164800000LL);  // високосний рік
}

TEST(uuid_has_version_four_format) {
  fake::CountingRandom random;
  std::string a = newUuid(random), b = newUuid(random);
  CHECK_EQ(a.size(), size_t{36});
  CHECK_EQ(a[14], '4');
  CHECK(a != b);
}

// ---------- фільтри ----------

TEST(median_filter_removes_single_spike) {
  MedianFilter filter(3);
  filter.add(50);
  filter.add(50);
  CHECK_EQ(filter.add(0), 50.0);   // один викид відкинуто
  CHECK_EQ(filter.add(0), 0.0);    // два підряд - це вже справжня зміна
}

TEST(moving_average_smooths_noise) {
  MovingAverage average(3);
  average.add(10);
  average.add(20);
  CHECK_EQ(average.add(30), 20.0);
  CHECK_EQ(average.add(40), 30.0);  // найстаріше значення витіснено
}

TEST(window_is_forced_odd_and_positive) {
  CHECK_EQ(normalizeWindow(0), size_t{1});
  CHECK_EQ(normalizeWindow(4), size_t{5});
  CHECK_EQ(normalizeWindow(7), size_t{7});
}

// ---------- налаштування ----------

TEST(factory_defaults_are_valid) {
  CHECK(validate(factoryDefaults()).empty());
}

TEST(settings_round_trip_through_json) {
  Settings s = factoryDefaults();
  s.net.ssid = "Басейн \"A\"";
  s.net.deviceKey = "k";
  s.run.power = PowerMode::Eco;
  s.limits.minLevelCm = 25.5;
  auto back = settingsFromJson(toJson(s));
  CHECK(back.has_value());
  CHECK_EQ(back->net.ssid, s.net.ssid);
  CHECK(back->run.power == PowerMode::Eco);
  CHECK_EQ(back->limits.minLevelCm, 25.5);
}

TEST(settings_with_invalid_values_are_rejected) {
  Settings s = factoryDefaults();
  s.run.batchSize = 501;
  s.limits.dryRunSeconds = 0;
  CHECK_EQ(validate(s).size(), size_t{2});
  CHECK(!settingsFromJson("{\"run\":{\"sampleIntervalS\":0}}"));
  CHECK(!settingsFromJson("зіпсовано"));
}

TEST(store_falls_back_to_defaults_on_corruption) {
  fake::MemoryStorage storage;
  storage.write("settings.json", "{\"run\":{\"sampleIntervalS\":-5}}");
  SettingsStore store(storage);
  bool defaults = false;
  Settings s = store.load(&defaults);
  CHECK(defaults);
  CHECK_EQ(s.run.sampleIntervalS, 5);
}

TEST(restore_defaults_keeps_network_and_key_but_factory_reset_clears_all) {
  fake::MemoryStorage storage;
  SettingsStore store(storage);
  Settings s = factoryDefaults();
  s.net.ssid = "pool";
  s.net.deviceKey = "key";
  s.run.sampleIntervalS = 99;
  s.run.power = PowerMode::Sleep;
  store.save(s);

  Settings restored = store.restoreOperationalDefaults(s);
  CHECK_EQ(restored.run.sampleIntervalS, 5);
  CHECK(restored.run.power == PowerMode::Normal);
  CHECK_EQ(restored.net.deviceKey, std::string("key"));
  CHECK_EQ(store.load().net.ssid, std::string("pool"));

  store.factoryReset();
  CHECK(storage.files.empty());
  CHECK_EQ(store.load().net.ssid, std::string(""));
}

TEST(server_config_is_applied_only_when_valid) {
  Thresholds limits;
  std::string error;
  auto good = json::parse(R"({"minWaterLevelCm":30,"minFlowLpm":12,"maxRunMinutes":60,
      "levelHysteresisCm":4,"filterWindow":5,"dryRunSeconds":8,"currentDeviationPercent":20,
      "baselineCurrentA":2.4,"commandTtlSeconds":90})");
  CHECK(applyServerConfig(*good, limits, error));
  CHECK_EQ(limits.minLevelCm, 30.0);
  CHECK_EQ(limits.baselineCurrentA, 2.4);
  CHECK_EQ(limits.maxCurrentA, 8.0);  // апаратну межу сервер не змінює

  Thresholds before = limits;
  auto bad = json::parse(R"({"minWaterLevelCm":-5,"minFlowLpm":12})");
  CHECK(!applyServerConfig(*bad, limits, error));
  CHECK(limits == before);
  CHECK(!applyServerConfig(*json::parse("{}"), limits, error));
}

// ---------- буфер і журнал ----------

static Reading reading(const std::string& id, double level = 50) {
  return Reading{id, 1797000000000LL, level, 24, 40, 2};
}

TEST(buffer_drops_oldest_when_full) {
  fake::MemoryStorage storage;
  TelemetryBuffer buffer(storage, 3);
  for (int i = 0; i < 5; i++) buffer.push(reading("id" + std::to_string(i)));
  CHECK_EQ(buffer.size(), size_t{3});
  CHECK_EQ(buffer.discarded(), size_t{2});
  CHECK_EQ(buffer.peek(1)[0].messageId, std::string("id2"));
}

TEST(buffer_survives_restart_and_skips_corrupt_lines) {
  fake::MemoryStorage storage;
  {
    TelemetryBuffer buffer(storage, 10);
    buffer.push(reading("a", 51.5));
    buffer.push(reading("b"));
    buffer.flush();
  }
  storage.files["telemetry.log"] += "сміття без табуляцій\n";
  TelemetryBuffer restored(storage, 10);
  restored.load();
  CHECK_EQ(restored.size(), size_t{2});
  CHECK_EQ(restored.peek(1)[0].levelCm, 51.5);
}

TEST(buffer_drop_removes_confirmed_prefix_only) {
  fake::MemoryStorage storage;
  TelemetryBuffer buffer(storage, 10);
  for (int i = 0; i < 4; i++) buffer.push(reading("id" + std::to_string(i)));
  buffer.drop(3);
  CHECK_EQ(buffer.size(), size_t{1});
  CHECK_EQ(buffer.peek(1)[0].messageId, std::string("id3"));
}

TEST(journal_remembers_commands_and_unreported_results) {
  fake::MemoryStorage storage;
  {
    CommandJournal journal(storage);
    journal.record({"c1", true, "", false});
    journal.record({"c2", false, "причина\tз табуляцією", false});
    journal.markReported("c1");
  }
  CommandJournal restored(storage);
  restored.load();
  CHECK(restored.contains("c1"));
  CHECK_EQ(restored.unreported().size(), size_t{1});
  CHECK_EQ(restored.unreported()[0].id, std::string("c2"));
  CHECK(!restored.unreported()[0].succeeded);
}

// ---------- захист ----------

namespace {
struct SafetyRig {
  fake::MemoryStorage storage;
  Thresholds limits;
  SafetyMonitor safety{storage, limits};
  SafetyVerdict tick(int64_t now, Sample s, bool running = true, bool button = false) {
    return safety.evaluate({now, s, running, button});
  }
};
}  // namespace

TEST(dry_run_latches_after_configured_time) {
  SafetyRig r;
  r.safety.pumpStarted(0);
  Sample dry{60, 24, 0, 2, true};
  CHECK(!r.tick(1000, dry).stopPump);
  CHECK(!r.tick(9000, dry).stopPump);
  SafetyVerdict verdict = r.tick(11000, dry);
  CHECK(verdict.stopPump);
  CHECK(verdict.fault == Fault::DryRun);
  CHECK(r.safety.latched() == Fault::DryRun);
}

TEST(short_flow_dip_does_not_stop_pump) {
  SafetyRig r;
  r.safety.pumpStarted(0);
  CHECK(!r.tick(1000, Sample{60, 24, 0, 2, true}).stopPump);
  CHECK(!r.tick(5000, Sample{60, 24, 40, 2, true}).stopPump);
  CHECK(!r.tick(15000, Sample{60, 24, 40, 2, true}).stopPump);
}

TEST(latched_fault_survives_restart_and_blocks_start) {
  SafetyRig r;
  r.safety.pumpStarted(0);
  r.tick(1000, Sample{60, 24, 0, 2, true});
  r.tick(12000, Sample{60, 24, 0, 2, true});

  SafetyMonitor restarted(r.storage, r.limits);
  restarted.load();
  std::string why;
  CHECK(restarted.latched() == Fault::DryRun);
  CHECK(!restarted.canStart(Sample{60, 24, 40, 2, true}, why));
  CHECK(restarted.clearLatched(false, why));
  CHECK(restarted.canStart(Sample{60, 24, 40, 2, true}, why));
}

TEST(low_level_stops_pump_and_start_needs_hysteresis) {
  SafetyRig r;
  r.safety.pumpStarted(0);
  SafetyVerdict verdict = r.tick(1000, Sample{19, 24, 40, 2, true});
  CHECK(verdict.stopPump);
  CHECK(verdict.fault == Fault::None);  // не блокування: після поповнення воду можна запускати
  std::string why;
  CHECK(!r.safety.canStart(Sample{22, 24, 0, 0, true}, why));   // 20 + гістерезис 3
  CHECK(r.safety.canStart(Sample{23, 24, 0, 0, true}, why));
}

TEST(overcurrent_must_persist_before_latching) {
  SafetyRig r;
  r.safety.pumpStarted(0);
  Sample high{60, 24, 40, 9.5, true};
  CHECK(!r.tick(1000, high).stopPump);
  CHECK(!r.tick(1500, Sample{60, 24, 40, 2, true}).stopPump);  // коротке перевищення скинуто
  CHECK(!r.tick(2000, high).stopPump);
  CHECK(r.tick(3100, high).stopPump);
  CHECK(r.safety.latched() == Fault::Overcurrent);
}

TEST(emergency_button_latches_and_clearing_needs_release) {
  SafetyRig r;
  SafetyVerdict verdict = r.tick(0, Sample{60, 24, 40, 2, true}, false, true);
  CHECK(verdict.fault == Fault::EmergencyStop);
  std::string why;
  CHECK(!r.safety.clearLatched(true, why));
  CHECK(r.safety.clearLatched(false, why));
  CHECK(r.safety.latched() == Fault::None);
}

TEST(sensor_failure_needs_three_bad_samples) {
  SafetyRig r;
  Sample bad;
  bad.valid = false;
  CHECK(!r.tick(0, bad).stopPump);
  CHECK(!r.tick(1000, bad).stopPump);
  SafetyVerdict verdict = r.tick(2000, bad);
  CHECK(verdict.stopPump);
  CHECK(verdict.fault == Fault::SensorFault);
  CHECK(r.safety.latched() == Fault::None);  // після відновлення датчика блокування зникає
}

TEST(max_run_time_stops_pump_without_latching) {
  SafetyRig r;
  r.limits.maxRunMinutes = 1;
  r.safety.pumpStarted(0);
  CHECK(!r.tick(30000, Sample{60, 24, 40, 2, true}).stopPump);
  CHECK(r.tick(61000, Sample{60, 24, 40, 2, true}).stopPump);
  CHECK(r.safety.latched() == Fault::None);
}

// ---------- повтори, живлення ----------

TEST(backoff_doubles_up_to_limit_and_resets) {
  Backoff backoff(1000, 8000);
  backoff.failure(0);
  CHECK(!backoff.ready(999));
  CHECK(backoff.ready(1000));
  backoff.failure(1000);
  CHECK(backoff.ready(3000));
  CHECK(!backoff.ready(2999));
  for (int i = 0; i < 5; i++) backoff.failure(0);
  CHECK_EQ(backoff.nextDelayMs(), int64_t{8000});
  backoff.success();
  CHECK(backoff.ready(0));
  CHECK_EQ(backoff.nextDelayMs(), int64_t{1000});
}

TEST(power_plan_depends_on_mode_and_pump_state) {
  RuntimeSettings run;
  run.sampleIntervalS = 5;
  run.reportIntervalS = 30;
  run.pollIntervalS = 10;

  run.power = PowerMode::Eco;
  Schedule eco = planSchedule(run, false, false);
  CHECK(eco.sampleMs >= 30000);
  CHECK(eco.reportMs > 30000);
  Schedule busy = planSchedule(run, true, false);
  CHECK_EQ(busy.sampleMs, int64_t{5000});  // захист не присипляємо, поки помпа працює

  run.power = PowerMode::Sleep;
  CHECK(planSchedule(run, false, false).deepSleepAllowed);
  CHECK(!planSchedule(run, true, false).deepSleepAllowed);
  CHECK(!planSchedule(run, false, true).deepSleepAllowed);
}

// ---------- клієнт сервера та OTA ----------

TEST(telemetry_body_clamps_out_of_range_values) {
  Reading r{"id", 1797341494123LL, 1500, -80, std::nan(""), 250};
  auto body = json::parse(ServerClient::telemetryBody({r}));
  CHECK(body.has_value());
  const auto& item = (*body)["readings"][0];
  CHECK_EQ(item["waterLevelCm"].asNumber(), 1000.0);
  CHECK_EQ(item["temperatureC"].asNumber(), -40.0);
  CHECK_EQ(item["flowLpm"].asNumber(), 0.0);
  CHECK_EQ(item["pumpCurrentA"].asNumber(), 100.0);
  CHECK_EQ(item["recordedAt"].asString(), std::string("2026-12-15T13:31:34.123Z"));
}

TEST(client_maps_statuses_to_outcomes) {
  fake::Http http;
  fake::RecordingLogger logger;
  ServerClient client(http, logger);
  client.setKey("k");
  std::vector<RemoteCommand> commands;
  int accepted, duplicates;
  std::vector<Reading> one{reading("a")};

  for (auto [status, expected] : std::vector<std::pair<int, Outcome>>{
           {0, Outcome::NetworkError}, {401, Outcome::Unauthorized}, {409, Outcome::Rejected},
           {400, Outcome::Rejected}, {503, Outcome::ServerError}}) {
    http.handler = [status = status](const HttpRequest&) { return HttpResponse{status, "", "помилка"}; };
    CHECK(client.sendTelemetry(one, accepted, duplicates) == expected);
  }
  http.handler = [](const HttpRequest& r) {
    CHECK_EQ(r.headers[0].first, std::string("X-Device-Key"));
    return HttpResponse{200, R"([{"id":"x1","mode":"Circulation","expiresAt":"2026-12-15T13:33:34+00:00"},
                                {"id":"x2","mode":"Strange"}])", ""};
  };
  CHECK(client.fetchCommands(commands) == Outcome::Ok);
  CHECK_EQ(commands.size(), size_t{1});  // невідомий режим пропущено
  CHECK(commands[0].mode == Mode::Circulation);
  CHECK_EQ(commands[0].expiresAtMs, int64_t{1797341614000LL});
}

namespace {
struct OtaRig {
  fake::Rig rig;
  ServerClient client{rig.http, rig.logger};
  OtaManager ota{rig.updater, client, rig.logger};
  std::string image = std::string(450, 'x');
  OtaRig() {
    rig.http.handler = [this](const HttpRequest&) { return HttpResponse{200, image, ""}; };
  }
  FirmwareOffer offer(const std::string& version = "1.1.0") {
    return {version, image.size(), sha256Hex(image)};
  }
};
}  // namespace

TEST(ota_installs_image_with_matching_checksum) {
  OtaRig r;
  OtaResult result = r.ota.install(r.offer());
  CHECK(result.status == OtaStatus::Installed);
  CHECK(r.rig.updater.finished);
  CHECK_EQ(r.rig.updater.staged, r.image);
}

TEST(ota_rejects_corrupted_image) {
  OtaRig r;
  FirmwareOffer offer = r.offer();
  r.image[10] = 'y';  // сервер віддав інші дані, ніж заявлено
  OtaResult result = r.ota.install(offer);
  CHECK(result.status == OtaStatus::Failed);
  CHECK(r.rig.updater.aborted);
  CHECK(!r.rig.updater.finished);
}

TEST(ota_skips_same_or_older_versions_and_bad_input) {
  OtaRig r;
  CHECK(r.ota.install(r.offer("1.0.0")).status == OtaStatus::Skipped);
  CHECK(r.ota.install(r.offer("0.9.9")).status == OtaStatus::Skipped);
  CHECK(r.ota.install(r.offer("abc")).status == OtaStatus::Skipped);
  FirmwareOffer huge = r.offer();
  huge.size = OtaManager::kMaxImageBytes + 1;
  CHECK(r.ota.install(huge).status == OtaStatus::Failed);
  CHECK(!r.rig.updater.began);
}

TEST(ota_aborts_when_server_sends_more_than_declared) {
  OtaRig r;
  FirmwareOffer offer = r.offer();
  r.image += "ще дані";
  CHECK(r.ota.install(offer).status == OtaStatus::Failed);
  CHECK(r.rig.updater.aborted);
}

TEST(version_comparison_is_numeric) {
  CHECK_EQ(compareVersions("1.9.0", "1.10.0"), -1);
  CHECK_EQ(compareVersions("2.0.0", "1.99.99"), 1);
  CHECK_EQ(compareVersions("1.0.0", "1.0.0"), 0);
  CHECK_EQ(compareVersions("1.0", "1.0.0"), 2);
}
