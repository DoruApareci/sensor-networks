#pragma once
#include <Arduino.h>
#include "config.h"

// Optional battery gauge through a resistor divider. Reports 0xFF when disabled.
class Battery {
 public:
  void begin() {
#if BATTERY_ENABLED
#if !defined(ARDUINO_ARCH_AVR)
    analogReadResolution(BATTERY_ADC_BITS);
#endif
    pinMode(BATTERY_PIN, INPUT);
    sample();
#endif
  }

  void update() {
#if BATTERY_ENABLED
    if (millis() - lastSampleMs_ >= BATTERY_SAMPLE_MS) sample();
#endif
  }

  bool known() const { return BATTERY_ENABLED != 0; }
  uint8_t percent() const { return known() ? percent_ : 0xFF; }
  bool low() const { return known() && percent_ < BATTERY_LOW_PERCENT; }

 private:
  void sample() {
    lastSampleMs_ = millis();
    const float maxAdc = (float)((1UL << BATTERY_ADC_BITS) - 1);
    const float v = analogRead(BATTERY_PIN) / maxAdc * BATTERY_ADC_REF_V * BATTERY_DIVIDER_RATIO;
    // simple exponential smoothing to avoid jumping percentages
    voltage_ = voltage_ < 0.1f ? v : voltage_ * 0.8f + v * 0.2f;
    float pct = (voltage_ - BATTERY_EMPTY_V) / (BATTERY_FULL_V - BATTERY_EMPTY_V) * 100.0f;
    if (pct < 0) pct = 0;
    if (pct > 100) pct = 100;
    percent_ = (uint8_t)(pct + 0.5f);
  }

  uint32_t lastSampleMs_ = 0;
  float voltage_ = 0;
  uint8_t percent_ = 0xFF;
};
