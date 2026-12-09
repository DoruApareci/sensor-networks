#pragma once
#include <Arduino.h>
#include <ArduinoBLE.h>
#include "protocol.h"

// The "server" side of the app protocol: GATT layout, advertising,
// auto re-advertising after disconnect, command dispatch and notifications.
class BleBackend {
 public:
  // Called for each packet written to the Command characteristic.
  using CommandHandler = void (*)(proto::Command cmd, uint8_t seq,
                                  const uint8_t* payload, uint8_t len);

  bool begin(const proto::InfoPacket& info, CommandHandler handler);
  void poll();

  bool connected() const { return connected_; }
  const char* deviceName() const { return name_; }

  // Notifies only when a client is subscribed; the value is always stored so
  // a plain read returns the latest data too.
  void publishState(const proto::StatePacket& s);
  void publishPosition(const proto::PositionPacket& p);
  void publishBattery(uint8_t percent);
  void respond(proto::Command cmd, uint8_t seq, proto::Status status,
               const void* payload = nullptr, uint8_t len = 0);

  // True once after a client connected or subscribed: the main loop should
  // push a full snapshot (state + position) immediately.
  bool takeSyncRequest();

 private:
  static void onConnected(BLEDevice central);
  static void onDisconnected(BLEDevice central);
  static void onCommandWritten(BLEDevice central, BLECharacteristic c);
  static void onSubscribed(BLEDevice central, BLECharacteristic c);

  char name_[24] = {0};
  bool connected_ = false;
  volatile bool syncRequested_ = false;
  CommandHandler handler_ = nullptr;
  uint32_t lastAdvertiseCheckMs_ = 0;
};

extern BleBackend ble;
