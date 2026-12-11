#pragma once
#include <Arduino.h>
#include <TinyGPS++.h>  // library "TinyGPSPlus" by Mikal Hart
#include "protocol.h"
#include "sky_tracker.h"

// Parses NMEA with TinyGPSPlus and runs the GPS part of the device state
// machine (IDLE / GPS_STARTING / SEARCHING / FIX_ACQUIRED / FIX_LOST /
// SEARCH_TIMEOUT / ERROR). It reads whatever the GPS stream has buffered;
// with SoftwareSerial that is only while the port is the active listener
// (BtLink decides when).
class GpsManager {
 public:
  void begin(Stream& serial, int enablePin, int enableLevel);
  void start();
  void stop();
  void restart();
  void update();                       // call every loop()

  bool running() const { return running_; }
  proto::DeviceState state() const { return state_; }
  proto::ErrorCode error() const { return error_; }

  void setSearchTimeout(uint16_t seconds) { searchTimeoutS_ = seconds; }
  uint16_t searchTimeout() const { return searchTimeoutS_; }

  // For the reception scheduler: bytes received so far and when the last came.
  uint32_t bytesReceived() const { return bytes_; }
  uint32_t lastByteMs() const { return lastByteMs_; }
  uint32_t sentencesOk() { return gps_.passedChecksum(); }
  uint32_t sentencesBad() { return gps_.failedChecksum(); }

  bool hasFreshFix();
  bool dataFlowing() const;
  uint8_t flags();                     // FLAG_GPS_* / LOCATION / ALTITUDE / TIME bits
  uint8_t satellites();
  uint16_t hdopX100();
  uint16_t searchSeconds() const;
  uint16_t fixAgeSeconds() const;
  bool fillPosition(proto::PositionPacket& out);
  const SkyTracker& sky() const { return sky_; }

 private:
  void setState(proto::DeviceState s, proto::ErrorCode e);
  void power(bool on);
  static int32_t toE7(const RawDegrees& r);
  static uint32_t toUnixTime(TinyGPSDate& d, TinyGPSTime& t);

  TinyGPSPlus gps_;
  SkyTracker sky_;
  Stream* serial_ = nullptr;
  int enablePin_ = -1;
  int enableLevel_ = HIGH;

  bool running_ = false;
  bool hadFix_ = false;
  bool gotBytes_ = false;
  uint32_t bytes_ = 0;
  uint32_t startMs_ = 0;
  uint32_t lastByteMs_ = 0;
  uint32_t searchStartMs_ = 0;   // 0 = not searching
  uint32_t lastFixMs_ = 0;
  uint32_t passedAtStart_ = 0;
  uint16_t searchTimeoutS_ = 0;

  proto::DeviceState state_ = proto::DeviceState::BOOTING;
  proto::ErrorCode error_ = proto::ErrorCode::NONE;
};
