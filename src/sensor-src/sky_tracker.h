#pragma once
#include <stdint.h>
#include <string.h>
#include "protocol.h"

// GPS-only GSV/GSA for the NEO-6M. Fixed buffers leave room for the AVR stack.
class SkyTracker {
 public:
  void encode(char value, uint32_t now);
  void expire(uint32_t now);
  void reset();
  const proto::SatelliteEntry* entries() const { return current_; }
  uint8_t count() const { return currentCount_; }
  uint8_t visible() const { return visible_; }
  uint8_t generation() const { return generation_; }
  uint8_t flags() const;

 private:
  void sentence(uint32_t now);
  void refreshUsed();
  static int number(const char* text);
  static int hex(char value);

  char line_[83] = {};
  uint8_t length_ = 0;
  proto::SatelliteEntry current_[proto::MAX_SKY_SATELLITES] = {};
  proto::SatelliteEntry pending_[proto::MAX_SKY_SATELLITES] = {};
  uint8_t used_[12] = {};
  uint8_t currentCount_ = 0, pendingCount_ = 0, visible_ = 0, generation_ = 0;
  uint8_t nextMessage_ = 0, totalMessages_ = 0, pendingVisible_ = 0;
  bool valid_ = false, usedKnown_ = false;
  uint32_t lastGsvMs_ = 0, lastGsaMs_ = 0, cycleMs_ = 0;
};
