#pragma once
#include <Arduino.h>
// Signatures copied from the AVR core 1.8.x SoftwareSerial.h (subset used here).
class SoftwareSerial : public Stream {
 public:
  SoftwareSerial(uint8_t receivePin, uint8_t transmitPin, bool inverse_logic = false) {}
  void begin(long speed) {}
  bool listen() { return true; }
  bool isListening() { return true; }
  int available() override { return 0; }
  int read() override { return -1; }
};
