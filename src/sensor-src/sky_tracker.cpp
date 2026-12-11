#include "sky_tracker.h"

int SkyTracker::hex(char c) {
  if (c >= '0' && c <= '9') return c - '0';
  if (c >= 'A' && c <= 'F') return c - 'A' + 10;
  if (c >= 'a' && c <= 'f') return c - 'a' + 10;
  return -1;
}

int SkyTracker::number(const char* text) {
  if (!text || !*text) return -1;
  int value = 0;
  for (; *text; ++text) {
    if (*text < '0' || *text > '9') return -1;
    value = value * 10 + (*text - '0');
    if (value > 999) return -1;
  }
  return value;
}

void SkyTracker::reset() {
  length_ = currentCount_ = pendingCount_ = visible_ = nextMessage_ = 0;
  valid_ = usedKnown_ = false;
  memset(used_, 0, sizeof(used_));
  ++generation_;
}

uint8_t SkyTracker::flags() const {
  return (valid_ ? proto::SKY_VALID : 0) | (usedKnown_ ? proto::SKY_USED_KNOWN : 0) |
         (visible_ > currentCount_ ? proto::SKY_TRUNCATED : 0);
}

void SkyTracker::refreshUsed() {
  for (uint8_t i = 0; i < currentCount_; ++i) {
    current_[i].signalAndUsed &= 0x7F;
    if (!usedKnown_) continue;
    for (uint8_t j = 0; j < 12; ++j)
      if (current_[i].id == used_[j]) { current_[i].signalAndUsed |= 0x80; break; }
  }
}

void SkyTracker::expire(uint32_t now) {
  if (nextMessage_ && now - cycleMs_ > 2000) nextMessage_ = 0;
  if (valid_ && now - lastGsvMs_ > 5000) { reset(); return; }
  if (usedKnown_ && now - lastGsaMs_ > 5000) {
    usedKnown_ = false;
    refreshUsed();
    ++generation_;
  }
}

void SkyTracker::encode(char c, uint32_t now) {
  if (c == '$') { length_ = 1; line_[0] = c; return; }
  if (!length_) return;
  if (c == '\r' || c == '\n') {
    line_[length_] = 0;
    sentence(now);
    length_ = 0;
  } else if (length_ < sizeof(line_) - 1) line_[length_++] = c;
  else length_ = 0;
}

void SkyTracker::sentence(uint32_t now) {
  char* star = strchr(line_, '*');
  if (!star || strlen(star + 1) != 2 || hex(star[1]) < 0 || hex(star[2]) < 0) return;
  uint8_t checksum = 0;
  for (char* p = line_ + 1; p < star; ++p) checksum ^= (uint8_t)*p;
  if (checksum != (uint8_t)((hex(star[1]) << 4) | hex(star[2]))) return;
  *star = 0;
  char* fields[21];
  uint8_t fieldsCount = 1;
  fields[0] = line_ + 1;
  for (char* p = line_ + 1; *p; ++p) {
    if (*p != ',') continue;
    *p = 0;
    if (fieldsCount == 21) return;
    fields[fieldsCount++] = p + 1;
  }
  if (strcmp(fields[0], "GPGSA") == 0) {
    if (fieldsCount < 18) return;
    int fix = number(fields[2]);
    if (fix < 1 || fix > 3) return;
    uint8_t used[12] = {};
    for (uint8_t i = 0; i < 12; ++i) {
      int id = number(fields[i + 3]);
      if (id > 255 || (id < 0 && *fields[i + 3])) return;
      used[i] = fix > 1 && id > 0 ? (uint8_t)id : 0;
    }
    memcpy(used_, used, sizeof(used_));
    usedKnown_ = true;
    lastGsaMs_ = now;
    refreshUsed();
    ++generation_;
    return;
  }
  if (strcmp(fields[0], "GPGSV") != 0 || fieldsCount < 4) return;
  int total = number(fields[1]), index = number(fields[2]), visible = number(fields[3]);
  if (total < 1 || total > 9 || index < 1 || index > total || visible < 0 || visible > 36) return;
  if (total != (visible ? (visible + 3) / 4 : 1)) return;
  if (index == 1) {
    nextMessage_ = 1;
    totalMessages_ = (uint8_t)total;
    pendingVisible_ = (uint8_t)visible;
    pendingCount_ = 0;
    cycleMs_ = now;
  }
  if (index != nextMessage_ || total != totalMessages_ || visible != pendingVisible_ || now - cycleMs_ > 2000) {
    nextMessage_ = 0;
    return;
  }
  int remaining = visible - (index - 1) * 4;
  int entries = remaining > 4 ? 4 : remaining;
  if (entries < 0 || fieldsCount < 4 + entries * 4) { nextMessage_ = 0; return; }
  for (int i = 0; i < entries; ++i) {
    int field = 4 + i * 4;
    int id = number(fields[field]), elevation = number(fields[field + 1]);
    int azimuth = number(fields[field + 2]), signal = number(fields[field + 3]);
    if (id < 1 || id > 255 || elevation > 90 || azimuth > 359 || signal > 99) { nextMessage_ = 0; return; }
    if ((elevation < 0 && *fields[field + 1]) || (azimuth < 0 && *fields[field + 2]) ||
        (signal < 0 && *fields[field + 3])) { nextMessage_ = 0; return; }
    for (uint8_t j = 0; j < pendingCount_; ++j)
      if (pending_[j].id == id) { nextMessage_ = 0; return; }
    if (pendingCount_ < proto::MAX_SKY_SATELLITES) {
      proto::SatelliteEntry& sat = pending_[pendingCount_++];
      sat.id = (uint8_t)id;
      sat.elevation = elevation < 0 ? 0xFF : (uint8_t)elevation;
      sat.azimuth = azimuth < 0 ? 0xFFFF : (uint16_t)azimuth;
      sat.signalAndUsed = signal < 0 ? 0x7F : (uint8_t)signal;
    }
  }
  if (index != total) { ++nextMessage_; return; }
  memcpy(current_, pending_, pendingCount_ * sizeof(proto::SatelliteEntry));
  currentCount_ = pendingCount_;
  visible_ = pendingVisible_;
  valid_ = true;
  lastGsvMs_ = now;
  nextMessage_ = 0;
  refreshUsed();
  ++generation_;
}
