#include "esp32_hal.hpp"

#include <DallasTemperature.h>
#include <HTTPClient.h>
#include <LittleFS.h>
#include <OneWire.h>
#include <Update.h>
#include <NimBLEDevice.h>
#include <WiFi.h>
#include <WiFiClientSecure.h>
#include <esp_ota_ops.h>
#include <esp_sleep.h>
#include <time.h>

#include <cmath>
#include <deque>
#include <mutex>

#include "pins.hpp"

namespace esp32 {

// ---------- час, журнал ----------

int64_t Clock32::unixMs() const {
  struct timeval now;
  gettimeofday(&now, nullptr);
  return static_cast<int64_t>(now.tv_sec) * 1000 + now.tv_usec / 1000;
}

void SerialLogger::log(LogLevel level, const std::string& message) {
  const char* tag = level == LogLevel::Info ? "INFO " : level == LogLevel::Warn ? "WARN " : "ERROR";
  Serial.printf("[%lu] %s %s\n", static_cast<unsigned long>(millis() / 1000), tag, message.c_str());
}

// ---------- сховище ----------

bool FlashStorage::begin() { return LittleFS.begin(true); }

std::optional<std::string> FlashStorage::read(const std::string& name) {
  File file = LittleFS.open(("/" + name).c_str(), "r");
  if (!file) return std::nullopt;
  std::string content;
  content.reserve(file.size());
  while (file.available()) content += static_cast<char>(file.read());
  return content;
}

bool FlashStorage::write(const std::string& name, const std::string& content) {
  std::string temp = "/" + name + ".tmp";
  File file = LittleFS.open(temp.c_str(), "w");
  if (!file) return false;
  size_t written = file.write(reinterpret_cast<const uint8_t*>(content.data()), content.size());
  file.close();
  if (written != content.size()) return false;
  LittleFS.remove(("/" + name).c_str());
  return LittleFS.rename(temp.c_str(), ("/" + name).c_str());
}

void FlashStorage::remove(const std::string& name) { LittleFS.remove(("/" + name).c_str()); }

void FlashStorage::clear() {
  File root = LittleFS.open("/");
  std::vector<std::string> names;
  for (File entry = root.openNextFile(); entry; entry = root.openNextFile()) names.push_back(entry.name());
  for (const std::string& name : names) LittleFS.remove(("/" + name).c_str());
}

// ---------- датчики ----------

namespace {

OneWire oneWire(pins::kTemperatureBus);
DallasTemperature temperatureSensor(&oneWire);
volatile uint32_t flowPulses = 0;
uint32_t lastFlowMs = 0;

void IRAM_ATTR onFlowPulse() { flowPulses = flowPulses + 1; }

/// Відстань до поверхні води, см; NaN, якщо відлуння немає.
float readDistanceCm() {
  digitalWrite(pins::kUltrasonicTrigger, LOW);
  delayMicroseconds(2);
  digitalWrite(pins::kUltrasonicTrigger, HIGH);
  delayMicroseconds(15);
  digitalWrite(pins::kUltrasonicTrigger, LOW);
  unsigned long echo = pulseIn(pins::kUltrasonicEcho, HIGH, 30000);
  if (echo == 0) return NAN;
  return static_cast<float>(echo) * 0.0343f / 2.0f;  // швидкість звуку 343 м/с
}

/// Діюче значення струму за 100 мс (5 періодів мережі 50 Гц).
float readCurrentA() {
  double sum = 0;
  int count = 0;
  uint32_t start = millis();
  while (millis() - start < 100) {
    float volts = analogReadMilliVolts(pins::kCurrentSense) / 1000.0f - pins::kCurrentOffsetVolts;
    sum += static_cast<double>(volts) * volts;
    count++;
  }
  return count == 0 ? NAN : static_cast<float>(std::sqrt(sum / count) / pins::kCurrentVoltsPerAmp);
}

}  // namespace

void SensorSuite::begin() {
  pinMode(pins::kUltrasonicTrigger, OUTPUT);
  pinMode(pins::kUltrasonicEcho, INPUT);
  pinMode(pins::kFlowPulse, INPUT_PULLUP);
  attachInterrupt(digitalPinToInterrupt(pins::kFlowPulse), onFlowPulse, RISING);
  temperatureSensor.begin();
  temperatureSensor.setWaitForConversion(true);
  lastFlowMs = millis();
}

Sample SensorSuite::read() {
  Sample sample;
  float distance = readDistanceCm();
  temperatureSensor.requestTemperatures();
  float temperature = temperatureSensor.getTempCByIndex(0);

  uint32_t now = millis();
  noInterrupts();
  uint32_t pulses = flowPulses;
  flowPulses = 0;
  interrupts();
  float seconds = static_cast<float>(now - lastFlowMs) / 1000.0f;
  lastFlowMs = now;
  float flow = seconds > 0 ? pulses / seconds / pins::kFlowPulsesPerLitrePerMin : 0;

  sample.levelCm = pins::kTankHeightCm - distance;
  sample.temperatureC = temperature;
  sample.flowLpm = flow;
  sample.currentA = readCurrentA();
  // DEVICE_DISCONNECTED_C (-127) і NaN відсікає перевірка правдоподібності в ядрі.
  sample.valid = !std::isnan(distance) && temperature > DEVICE_DISCONNECTED_C;
  return sample;
}

// ---------- помпа, кнопка ----------

void PumpOutput::begin() {
  pinMode(pins::kPumpDriver, OUTPUT);
  digitalWrite(pins::kPumpDriver, LOW);  // після скидання помпа вимкнена
}

void PumpOutput::apply(Mode mode) {
  mode_ = mode;
  digitalWrite(pins::kPumpDriver, isRunning(mode) ? HIGH : LOW);
}

void StopButton::begin() { pinMode(pins::kEmergencyButton, INPUT_PULLUP); }

bool StopButton::pressed() { return digitalRead(pins::kEmergencyButton) == HIGH; }

// ---------- мережа ----------

void HttpClient32::setServer(const std::string& host, uint16_t port, bool useTls) {
  host_ = host;
  port_ = port;
  tls_ = useTls;
}

HttpResponse HttpClient32::send(const HttpRequest& request, const BodySink& sink) {
  HttpResponse response;
  std::string url = std::string(tls_ ? "https://" : "http://") + host_ + ":" + std::to_string(port_) + request.path;

  WiFiClient plain;
  WiFiClientSecure secure;
  HTTPClient http;
  http.setTimeout(10000);
  http.setReuse(false);
  bool started;
  if (tls_) {
    // Корінний сертифікат сервера має бути вшитий у прошивку (secure.setCACert),
    // інакше перевірка вузла вимкнена - це допустимо лише для налагодження.
    secure.setInsecure();
    started = http.begin(secure, url.c_str());
  } else {
    started = http.begin(plain, url.c_str());
  }
  if (!started) {
    response.error = "некоректна адреса";
    return response;
  }
  for (const auto& header : request.headers) http.addHeader(header.first.c_str(), header.second.c_str());

  int status = http.sendRequest(request.method.c_str(), const_cast<uint8_t*>(reinterpret_cast<const uint8_t*>(request.body.data())),
                                request.body.size());
  if (status <= 0) {
    response.error = HTTPClient::errorToString(status).c_str();
    http.end();
    return response;
  }
  response.status = status;

  if (sink && response.ok()) {
    WiFiClient* stream = http.getStreamPtr();
    uint8_t chunk[1024];
    int remaining = http.getSize();
    while (http.connected() && (remaining > 0 || remaining == -1)) {
      size_t available = stream->available();
      if (available == 0) {
        delay(5);
        continue;
      }
      int count = stream->readBytes(chunk, std::min(available, sizeof chunk));
      if (count <= 0) break;
      if (!sink(chunk, static_cast<size_t>(count))) {
        response.status = 0;
        response.error = "завантаження перервано";
        http.end();
        return response;
      }
      if (remaining > 0) remaining -= count;
    }
  } else {
    response.body = http.getString().c_str();
  }
  http.end();
  return response;
}

bool WifiStation::connect(const std::string& ssid, const std::string& password) {
  WiFi.mode(WIFI_STA);
  WiFi.begin(ssid.c_str(), password.c_str());
  uint32_t start = millis();
  while (WiFi.status() != WL_CONNECTED && millis() - start < 10000) delay(100);
  if (WiFi.status() == WL_CONNECTED) configTime(0, 0, "pool.ntp.org", "time.google.com");
  return WiFi.status() == WL_CONNECTED;
}

bool WifiStation::isConnected() { return WiFi.status() == WL_CONNECTED; }

void WifiStation::disconnect() { WiFi.disconnect(true); }

// ---------- живлення ----------

void PowerManager32::deepSleep(int64_t ms) {
  digitalWrite(pins::kPumpDriver, LOW);
  WiFi.disconnect(true);
  esp_sleep_enable_timer_wakeup(static_cast<uint64_t>(ms) * 1000);
  esp_deep_sleep_start();  // повернення не відбувається: після пробудження програма стартує заново
}

void PowerManager32::reboot() { ESP.restart(); }

// ---------- OTA ----------

bool OtaUpdater::begin(size_t size) { return Update.begin(size); }

bool OtaUpdater::write(const uint8_t* data, size_t size) { return Update.write(const_cast<uint8_t*>(data), size) == size; }

bool OtaUpdater::finish() { return Update.end(true); }

void OtaUpdater::abort() { Update.abort(); }

bool OtaUpdater::bootPending() {
  esp_ota_img_states_t state;
  const esp_partition_t* running = esp_ota_get_running_partition();
  return esp_ota_get_state_partition(running, &state) == ESP_OK && state == ESP_OTA_IMG_PENDING_VERIFY;
}

bool OtaUpdater::selfTest() {
  // Новий образ має підняти файлову систему та датчики; решту підтверджує сервер.
  return LittleFS.totalBytes() > 0;
}

void OtaUpdater::confirm() { esp_ota_mark_app_valid_cancel_rollback(); }

void OtaUpdater::rollback() { esp_ota_mark_app_invalid_rollback_and_reboot(); }

// ---------- BLE ----------
// Використано NimBLE: стек Bluedroid разом із Wi-Fi не вміщується в розділ застосунку для OTA.

namespace {

NimBLEServer* bleServer = nullptr;
NimBLECharacteristic* bleTx = nullptr;
BleServiceChannel* bleOwner = nullptr;
std::mutex bleMutex;
std::string bleBuffer;               // байти, що ще не склали повний рядок
std::deque<std::string> bleLines;    // повні рядки, готові до виконання

class ServerCallbacks : public NimBLEServerCallbacks {
  void onConnect(NimBLEServer*) override { if (bleOwner) bleOwner->onConnection(true); }
  void onDisconnect(NimBLEServer*) override {
    if (bleOwner) bleOwner->onConnection(false);
    if (bleOwner && bleOwner->enabled()) NimBLEDevice::startAdvertising();
  }
};

class RxCallbacks : public NimBLECharacteristicCallbacks {
  void onWrite(NimBLECharacteristic* characteristic) override {
    if (bleOwner) bleOwner->onReceive(characteristic->getValue());
  }
};

}  // namespace

void BleServiceChannel::begin() {
  bleOwner = this;
  uint64_t mac = ESP.getEfuseMac();
  char name[24];
  snprintf(name, sizeof name, "AquaContour-%02X%02X", static_cast<unsigned>((mac >> 32) & 0xFF),
           static_cast<unsigned>((mac >> 40) & 0xFF));
  NimBLEDevice::init(name);
  // Шифроване з'єднання з обʼєднанням; зміни налаштувань додатково потребують PIN-коду консолі.
  NimBLEDevice::setSecurityAuth(true, false, true);
  NimBLEDevice::setSecurityIOCap(BLE_HS_IO_NO_INPUT_OUTPUT);

  bleServer = NimBLEDevice::createServer();
  bleServer->setCallbacks(new ServerCallbacks());
  NimBLEService* service = bleServer->createService(kServiceUuid);
  NimBLECharacteristic* rx = service->createCharacteristic(
      kRxUuid, NIMBLE_PROPERTY::WRITE | NIMBLE_PROPERTY::WRITE_NR | NIMBLE_PROPERTY::WRITE_ENC);
  rx->setCallbacks(new RxCallbacks());
  bleTx = service->createCharacteristic(kTxUuid, NIMBLE_PROPERTY::NOTIFY);
  service->start();
  NimBLEAdvertising* advertising = NimBLEDevice::getAdvertising();
  advertising->addServiceUUID(kServiceUuid);
  advertising->setScanResponse(true);
}

void BleServiceChannel::setEnabled(bool enabled) {
  if (enabled == enabled_) return;
  enabled_ = enabled;
  if (enabled) {
    NimBLEDevice::startAdvertising();
  } else {
    NimBLEDevice::stopAdvertising();
    if (bleServer && connected_) {
      for (uint16_t id : bleServer->getPeerDevices()) bleServer->disconnect(id);
    }
  }
}

void BleServiceChannel::onConnection(bool connected) { connected_ = connected; }

void BleServiceChannel::onReceive(const std::string& bytes) {
  std::lock_guard<std::mutex> lock(bleMutex);
  for (char c : bytes) {
    if (c == '\n' || c == '\r') {
      if (!bleBuffer.empty()) bleLines.push_back(bleBuffer);
      bleBuffer.clear();
    } else if (bleBuffer.size() < 200) {
      bleBuffer += c;
    }
  }
}

bool BleServiceChannel::readLine(std::string& line) {
  std::lock_guard<std::mutex> lock(bleMutex);
  if (bleLines.empty()) return false;
  line = bleLines.front();
  bleLines.pop_front();
  return true;
}

void BleServiceChannel::write(const std::string& message) {
  if (!connected_ || !bleTx) return;
  std::string payload = message + '\x04';   // EOT: відповідь закінчилась
  constexpr size_t kChunk = 20;              // безпечний розмір пакета за MTU 23
  for (size_t at = 0; at < payload.size(); at += kChunk) {
    size_t n = std::min(kChunk, payload.size() - at);
    bleTx->setValue(reinterpret_cast<uint8_t*>(&payload[at]), n);
    bleTx->notify();
    delay(8);
  }
}

}  // namespace esp32
