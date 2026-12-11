#include "gps_manager.h"
#include "config.h"

using proto::DeviceState;
using proto::ErrorCode;

void GpsManager::begin(Stream& serial, int enablePin, int enableLevel) {
  serial_ = &serial;  // already begun by the caller (SoftwareSerial)
  enablePin_ = enablePin;
  enableLevel_ = enableLevel;
  searchTimeoutS_ = GPS_DEFAULT_SEARCH_TIMEOUT_S;
  if (enablePin_ >= 0) pinMode(enablePin_, OUTPUT);
  power(false);
  setState(DeviceState::IDLE, ErrorCode::NONE);
}

void GpsManager::power(bool on) {
  if (enablePin_ >= 0) digitalWrite(enablePin_, on ? enableLevel_ : !enableLevel_);
}

void GpsManager::start() {
  if (running_ || !serial_) return;
  power(true);
  running_ = true;
  hadFix_ = false;
  gotBytes_ = false;
  startMs_ = millis();
  searchStartMs_ = startMs_;
  lastFixMs_ = 0;
  passedAtStart_ = gps_.passedChecksum();
  sky_.reset();
  setState(DeviceState::GPS_STARTING, ErrorCode::NONE);
}

void GpsManager::stop() {
  if (!running_) return;
  running_ = false;
  sky_.reset();
  power(false);
  searchStartMs_ = 0;
  setState(DeviceState::IDLE, ErrorCode::NONE);
}

void GpsManager::restart() {
  stop();
  start();
}

bool GpsManager::dataFlowing() const {
  return running_ && gotBytes_ && (millis() - lastByteMs_ < GPS_NO_DATA_TIMEOUT_MS);
}

bool GpsManager::hasFreshFix() {
  return running_ && gps_.location.isValid() && gps_.location.age() < GPS_FIX_STALE_MS;
}

void GpsManager::update() {
  if (!running_) return;

  while (serial_->available() > 0) {
    char value = (char)serial_->read();
    gps_.encode(value);
    sky_.encode(value, millis());
    gotBytes_ = true;
    bytes_++;
    lastByteMs_ = millis();
  }

  const uint32_t now = millis();
  sky_.expire(now);

  // 1) Is the module talking at all?
  if (!dataFlowing()) {
    if (now - startMs_ < GPS_NO_DATA_TIMEOUT_MS && !gotBytes_) {
      setState(DeviceState::GPS_STARTING, ErrorCode::NONE);
    } else {
      setState(DeviceState::ERROR, ErrorCode::GPS_NOT_RESPONDING);
    }
    return;
  }

  // 2) Bytes arrive, but are they valid NMEA? (typical symptom of wrong baud)
  if (gps_.passedChecksum() == passedAtStart_) {
    if (now - startMs_ > GPS_NO_DATA_TIMEOUT_MS) {
      setState(DeviceState::ERROR, ErrorCode::GPS_BAD_DATA);
    } else {
      setState(DeviceState::GPS_STARTING, ErrorCode::NONE);
    }
    return;
  }

  // 3) Fix logic
  if (hasFreshFix()) {
    hadFix_ = true;
    lastFixMs_ = now - gps_.location.age();
    searchStartMs_ = 0;
    setState(DeviceState::FIX_ACQUIRED, ErrorCode::NONE);
    return;
  }

  if (searchStartMs_ == 0) searchStartMs_ = now;  // just lost the fix
  const bool timedOut = searchTimeoutS_ != 0 &&
                        (now - searchStartMs_) >= (uint32_t)searchTimeoutS_ * 1000UL;
  if (timedOut) {
    setState(DeviceState::SEARCH_TIMEOUT, ErrorCode::FIX_TIMEOUT);
  } else {
    setState(hadFix_ ? DeviceState::FIX_LOST : DeviceState::SEARCHING, ErrorCode::NONE);
  }
}

void GpsManager::setState(DeviceState s, ErrorCode e) {
  if (s == state_ && e == error_) return;
#if DEBUG_LOG
  Serial.print(F("[gps] state "));
  Serial.print((int)state_);
  Serial.print(F(" -> "));
  Serial.print((int)s);
  Serial.print(F(" error "));
  Serial.println((int)e);
#endif
  state_ = s;
  error_ = e;
}

uint8_t GpsManager::flags() {
  uint8_t f = 0;
  if (running_) f |= proto::FLAG_GPS_POWERED;
  if (dataFlowing()) f |= proto::FLAG_GPS_DATA;
  if (hasFreshFix()) f |= proto::FLAG_LOCATION_VALID;
  if (hasFreshFix() && gps_.altitude.isValid()) f |= proto::FLAG_ALTITUDE_VALID;
  if (running_ && gps_.date.isValid() && gps_.time.isValid() && gps_.date.year() > 2000)
    f |= proto::FLAG_TIME_VALID;
  return f;
}

uint8_t GpsManager::satellites() {
  if (!running_ || !gps_.satellites.isValid()) return 0;
  uint32_t n = gps_.satellites.value();
  return n > 255 ? 255 : (uint8_t)n;
}

uint16_t GpsManager::hdopX100() {
  if (!running_ || !gps_.hdop.isValid()) return 0xFFFF;
  int32_t v = gps_.hdop.value();  // already hundredths
  if (v < 0) return 0xFFFF;
  return v > 0xFFFE ? 0xFFFE : (uint16_t)v;
}

uint16_t GpsManager::searchSeconds() const {
  if (!running_ || searchStartMs_ == 0) return 0;
  uint32_t s = (millis() - searchStartMs_) / 1000UL;
  return s > 0xFFFF ? 0xFFFF : (uint16_t)s;
}

uint16_t GpsManager::fixAgeSeconds() const {
  if (!hadFix_) return 0xFFFF;
  uint32_t s = (millis() - lastFixMs_) / 1000UL;
  return s > 0xFFFE ? 0xFFFE : (uint16_t)s;
}

bool GpsManager::fillPosition(proto::PositionPacket& p) {
  if (!hasFreshFix()) return false;
  // Raw degrees: on AVR double is 32-bit float, too coarse for 1e-7 deg.
  p.latE7 = toE7(gps_.location.rawLat());
  p.lonE7 = toE7(gps_.location.rawLng());
  p.altitudeCm = gps_.altitude.isValid() ? (int32_t)lround(gps_.altitude.meters() * 100.0) : 0;
  double speed = gps_.speed.isValid() ? gps_.speed.mps() * 100.0 : 0.0;
  p.speedCmS = speed > 65535.0 ? 65535 : (uint16_t)lround(speed);
  p.courseCdeg = gps_.course.isValid() ? (uint16_t)(gps_.course.value() % 36000) : 0;
  p.unixTime = (flags() & proto::FLAG_TIME_VALID) ? toUnixTime(gps_.date, gps_.time) : 0;
  return true;
}

int32_t GpsManager::toE7(const RawDegrees& r) {
  const int32_t v = (int32_t)r.deg * 10000000L + (int32_t)((r.billionths + 50UL) / 100UL);
  return r.negative ? -v : v;
}

// Days-from-civil (H. Hinnant), valid for the Gregorian calendar.
uint32_t GpsManager::toUnixTime(TinyGPSDate& d, TinyGPSTime& t) {
  int32_t y = d.year();
  const uint32_t m = d.month();
  const uint32_t day = d.day();
  y -= m <= 2;
  const int32_t era = (y >= 0 ? y : y - 399) / 400;
  const uint32_t yoe = (uint32_t)(y - era * 400);
  const uint32_t doy = (153 * (m + (m > 2 ? -3 : 9)) + 2) / 5 + day - 1;
  const uint32_t doe = yoe * 365 + yoe / 4 - yoe / 100 + doy;
  const int32_t days = era * 146097 + (int32_t)doe - 719468;
  return (uint32_t)days * 86400UL + t.hour() * 3600UL + t.minute() * 60UL + t.second();
}
