#pragma once
#include <Arduino.h>
#include <SoftwareSerial.h>
#include "protocol.h"

// The "server" side of the app protocol over an HC-05 (Classic Bluetooth SPP,
// i.e. a transparent serial byte stream): framing, command dispatch, pushes.
//
// It also owns the reception time-sharing between the two SoftwareSerial
// ports (only one can receive at a time on AVR):
//   GPS window : listen to the GPS until its NMEA burst ends (20 ms silence).
//   APP window : listen to the phone until shortly before the next burst.
// All transmissions to the phone happen in the APP window, so sending never
// corrupts GPS reception. Commands sent by the app during a GPS window are
// lost; the app retries after a timeout (see README).
class BtLink {
 public:
  using CommandHandler = void (*)(proto::Command cmd, uint8_t seq,
                                  const uint8_t* payload, uint8_t len);

  void begin(SoftwareSerial& bt, SoftwareSerial& gps, CommandHandler handler);

  // Call every loop() with the GPS byte counters (GpsManager::bytesReceived /
  // lastByteMs) and whether the GPS is running (when stopped, the phone gets
  // the receiver full time).
  void update(bool gpsRunning, uint32_t gpsBytes, uint32_t gpsLastByteMs);

  bool listeningToGps() const { return mode_ == Mode::GPS; }
  bool canSend() const { return mode_ == Mode::APP; }  // only send in APP windows
  bool connected() const { return connected_; }
  uint32_t appWindowMs() const { return appMs_; }  // total time spent in APP windows

  // True once after the app (re)appeared: push a full snapshot now.
  bool takeSyncRequest();

  void sendState(const proto::StatePacket& s);
  void sendPosition(const proto::PositionPacket& p);
  void sendSatellites(const proto::SatelliteChunkHeader& header, const proto::SatelliteEntry* entries, uint8_t count);
  void respond(proto::Command cmd, uint8_t seq, proto::Status status,
               const void* payload = nullptr, uint8_t len = 0);

 private:
  enum class Mode : uint8_t { GPS, APP };
  enum class Rx : uint8_t { SOF, TYPE, LEN, PAYLOAD, CRC };

  void listenGps(uint32_t now, uint32_t gpsBytes);
  void openAppWindow(uint32_t now, uint32_t until);
  void feed(uint8_t b, uint32_t now);
  void onFrame(uint8_t type, const uint8_t* data, uint8_t len, uint32_t now);
  void sendFrame(proto::FrameType type, const void* payload, uint8_t len);
  static uint8_t crc8(uint8_t crc, uint8_t b);

  SoftwareSerial* bt_ = nullptr;
  SoftwareSerial* gps_ = nullptr;
  CommandHandler handler_ = nullptr;

  Mode mode_ = Mode::GPS;
  uint32_t listenStartMs_ = 0;
  uint32_t gpsBytesAtListen_ = 0;
  uint32_t burstStartMs_ = 0;    // first GPS byte of this burst, 0 = none yet
  uint32_t appUntilMs_ = 0;
  uint32_t lastAppByteMs_ = 0;

  Rx rx_ = Rx::SOF;
  uint8_t rxType_ = 0;
  uint8_t rxLen_ = 0;
  uint8_t rxPos_ = 0;
  uint8_t rxCrc_ = 0;
  uint8_t rxBuf_[proto::MAX_PACKET];

  bool connected_ = false;
  bool syncRequested_ = false;
  uint32_t lastFrameMs_ = 0;
  uint32_t appMs_ = 0;
  uint32_t appOpenedMs_ = 0;
};
