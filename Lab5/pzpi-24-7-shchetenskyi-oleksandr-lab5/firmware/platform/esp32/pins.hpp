// Розподіл виводів ESP32 (плата DevKit V1) і параметри датчиків.
#pragma once

namespace pins {

constexpr int kUltrasonicTrigger = 25;  // JSN-SR04T: датчик рівня води
constexpr int kUltrasonicEcho = 26;
constexpr int kTemperatureBus = 4;      // DS18B20 (1-Wire, підтяжка 4,7 кОм до 3,3 В)
constexpr int kFlowPulse = 27;          // YF-S201: імпульсний витратомір
constexpr int kCurrentSense = 34;       // ACS712-20A через дільник напруги (лише вхід)
constexpr int kPumpDriver = 23;         // затвор MOSFET мініпомпи
constexpr int kEmergencyButton = 32;    // кнопка зупинки; нормально замкнена до землі

constexpr float kTankHeightCm = 100.0f;           // відстань від датчика до дна
constexpr float kFlowPulsesPerLitrePerMin = 7.5f; // f[Гц] = 7,5 * Q[л/хв]
constexpr float kCurrentOffsetVolts = 1.65f;      // вихід ACS712 за нульового струму
constexpr float kCurrentVoltsPerAmp = 0.1f;       // 100 мВ/А для ACS712-20A

}  // namespace pins
