#include "ble_backend.h"
#include "config.h"

using namespace proto;

BleBackend ble;

// ---------------------------------------------------------- GATT layout ----
static BLEService gpsService(GPS_SERVICE_UUID);
static BLECharacteristic infoChar(CHAR_INFO_UUID, BLERead, sizeof(InfoPacket), true);
static BLECharacteristic commandChar(CHAR_COMMAND_UUID, BLEWrite | BLEWriteWithoutResponse,
                                     MAX_PACKET, false);
static BLECharacteristic responseChar(CHAR_RESPONSE_UUID, BLENotify, MAX_PACKET, false);
static BLECharacteristic stateChar(CHAR_STATE_UUID, BLERead | BLENotify, sizeof(StatePacket), true);
static BLECharacteristic positionChar(CHAR_POSITION_UUID, BLERead | BLENotify,
                                      sizeof(PositionPacket), true);

static BLEService batteryService(BATTERY_SERVICE_UUID);
static BLEUnsignedCharCharacteristic batteryLevelChar(BATTERY_LEVEL_UUID, BLERead | BLENotify);

static BLEService deviceInfoService(DEVICE_INFO_SERVICE_UUID);
static BLEStringCharacteristic manufacturerChar(MANUFACTURER_NAME_UUID, BLERead, 20);
static BLEStringCharacteristic modelChar(MODEL_NUMBER_UUID, BLERead, 20);
static BLEStringCharacteristic firmwareChar(FIRMWARE_REV_UUID, BLERead, 12);

// ------------------------------------------------------------- lifecycle ---
bool BleBackend::begin(const InfoPacket& info, CommandHandler handler) {
  handler_ = handler;
  if (!BLE.begin()) return false;

  // Unique, human readable name: "<prefix>-<last 4 hex digits of MAC>"
  String mac = BLE.address();  // "aa:bb:cc:dd:ee:ff"
  mac.replace(":", "");
  mac.toUpperCase();
  snprintf(name_, sizeof(name_), "%s-%s", DEVICE_NAME_PREFIX,
           mac.length() >= 4 ? mac.substring(mac.length() - 4).c_str() : "0000");

  BLE.setLocalName(name_);
  BLE.setDeviceName(name_);
  BLE.setAdvertisedService(gpsService);  // the app scans filtering on this UUID

  gpsService.addCharacteristic(infoChar);
  gpsService.addCharacteristic(commandChar);
  gpsService.addCharacteristic(responseChar);
  gpsService.addCharacteristic(stateChar);
  gpsService.addCharacteristic(positionChar);
  BLE.addService(gpsService);

#if BATTERY_ENABLED  // only expose the SIG battery service when we can measure it
  batteryService.addCharacteristic(batteryLevelChar);
  BLE.addService(batteryService);
#endif

  deviceInfoService.addCharacteristic(manufacturerChar);
  deviceInfoService.addCharacteristic(modelChar);
  deviceInfoService.addCharacteristic(firmwareChar);
  BLE.addService(deviceInfoService);

  infoChar.writeValue(&info, sizeof(info));
  manufacturerChar.writeValue(MANUFACTURER_NAME);
  modelChar.writeValue(MODEL_NAME);
  char fw[12];
  snprintf(fw, sizeof(fw), "%u.%u.%u", info.fwMajor, info.fwMinor, info.fwPatch);
  firmwareChar.writeValue(fw);
  batteryLevelChar.writeValue(0);

  BLE.setEventHandler(BLEConnected, onConnected);
  BLE.setEventHandler(BLEDisconnected, onDisconnected);
  commandChar.setEventHandler(BLEWritten, onCommandWritten);
  stateChar.setEventHandler(BLESubscribed, onSubscribed);
  positionChar.setEventHandler(BLESubscribed, onSubscribed);

  BLE.advertise();
#if DEBUG_LOG
  Serial.print(F("[ble] advertising as "));
  Serial.println(name_);
#endif
  return true;
}

void BleBackend::poll() { BLE.poll(); }

bool BleBackend::takeSyncRequest() {
  if (!syncRequested_) return false;
  syncRequested_ = false;
  return true;
}

// ---------------------------------------------------------------- events ---
void BleBackend::onConnected(BLEDevice central) {
  ble.connected_ = true;
  ble.syncRequested_ = true;
#if DEBUG_LOG
  Serial.print(F("[ble] connected: "));
  Serial.println(central.address());
#endif
}

void BleBackend::onDisconnected(BLEDevice central) {
  ble.connected_ = false;
#if DEBUG_LOG
  Serial.print(F("[ble] disconnected: "));
  Serial.println(central.address());
#endif
  // Automatic reconnection: become discoverable again right away.
  BLE.advertise();
}

void BleBackend::onSubscribed(BLEDevice, BLECharacteristic) {
  ble.syncRequested_ = true;
}

void BleBackend::onCommandWritten(BLEDevice, BLECharacteristic c) {
  const uint8_t* data = c.value();
  const int len = c.valueLength();
  if (len < CMD_HEADER) {
    // Can't even read cmd/seq; answer with cmd 0 so the app sees the error.
    ble.respond((Command)0, 0, Status::INVALID_LENGTH);
    return;
  }
  if (ble.handler_) {
    ble.handler_((Command)data[0], data[1], data + CMD_HEADER, (uint8_t)(len - CMD_HEADER));
  }
}

// ------------------------------------------------------------ publishing ---
void BleBackend::publishState(const StatePacket& s) {
  stateChar.writeValue(&s, sizeof(s));
}

void BleBackend::publishPosition(const PositionPacket& p) {
  positionChar.writeValue(&p, sizeof(p));
}

void BleBackend::publishBattery(uint8_t percent) {
  if (percent > 100) return;
  if (batteryLevelChar.value() != percent) batteryLevelChar.writeValue(percent);
}

void BleBackend::respond(Command cmd, uint8_t seq, Status status, const void* payload, uint8_t len) {
  uint8_t buf[MAX_PACKET];
  if (len > MAX_PACKET - RESP_HEADER) len = MAX_PACKET - RESP_HEADER;
  buf[0] = (uint8_t)cmd;
  buf[1] = seq;
  buf[2] = (uint8_t)status;
  if (payload && len) memcpy(buf + RESP_HEADER, payload, len);
  responseChar.writeValue(buf, RESP_HEADER + len);
}
