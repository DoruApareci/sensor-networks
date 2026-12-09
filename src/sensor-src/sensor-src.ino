// =============================================================================
//  sensor-src : GPS sensor node exposing a BLE "backend" for the mobile app.
//
//  - Advertises a custom GATT service, re-advertises automatically after a
//    disconnect so the app can reconnect without user action.
//  - The app sends commands ("endpoints") to the Command characteristic and
//    gets answers on the Response characteristic.
//  - Device state (booting / searching satellites / fix / errors ...),
//    position and battery are pushed as notifications.
//
//  Protocol: see protocol.h and README.md. Wiring/board: see config.h.
//  Libraries: ArduinoBLE, TinyGPSPlus.
// =============================================================================
#include "config.h"
#include "protocol.h"
#include "gps_manager.h"
#include "ble_backend.h"
#include "battery.h"

using namespace proto;

static GpsManager gps;
static Battery battery;

static uint16_t updateIntervalMs = DEFAULT_UPDATE_INTERVAL_MS;
static uint32_t lastPublishMs = 0;
static StatePacket lastState = {};
static bool bleReady = false;

// ----------------------------------------------------------- helpers -------
static BoardId detectBoard() {
#if defined(ARDUINO_ARDUINO_NANO33BLE) || defined(ARDUINO_NANO33BLE)
  return BoardId::NANO_33_BLE;
#elif defined(ARDUINO_SAMD_NANO_33_IOT)
  return BoardId::NANO_33_IOT;
#elif defined(ARDUINO_UNOR4_WIFI)
  return BoardId::UNO_R4_WIFI;
#elif defined(ARDUINO_NANO_RP2040_CONNECT)
  return BoardId::NANO_RP2040;
#else
  return BoardId::UNKNOWN;
#endif
}

static InfoPacket makeInfo() {
  InfoPacket info = {};
  info.protocolVersion = PROTOCOL_VERSION;
  info.fwMajor = FW_VERSION_MAJOR;
  info.fwMinor = FW_VERSION_MINOR;
  info.fwPatch = FW_VERSION_PATCH;
  info.boardId = (uint8_t)detectBoard();
  info.capabilities = (BATTERY_ENABLED ? 0x01 : 0) | (GPS_ENABLE_PIN >= 0 ? 0x02 : 0);
  return info;
}

static StatePacket makeState() {
  StatePacket s = {};
  s.state = (uint8_t)gps.state();
  s.error = (uint8_t)gps.error();
  s.flags = gps.flags();
  if (battery.known()) s.flags |= FLAG_BATTERY_KNOWN;
  if (battery.low()) s.flags |= FLAG_LOW_BATTERY;
  s.satellites = gps.satellites();
  s.hdopX100 = gps.hdopX100();
  s.batteryPercent = battery.percent();
  s.searchSeconds = gps.searchSeconds();
  s.fixAgeSeconds = gps.fixAgeSeconds();
  s.uptimeSeconds = millis() / 1000UL;
  return s;
}

static SettingsPacket makeSettings() {
  SettingsPacket s;
  s.updateIntervalMs = updateIntervalMs;
  s.searchTimeoutS = gps.searchTimeout();
  s.gpsAutoStart = GPS_AUTO_START;
  return s;
}

// A change the app must see immediately (not just a counter ticking).
static bool significantChange(const StatePacket& a, const StatePacket& b) {
  return a.state != b.state || a.error != b.error || a.flags != b.flags ||
         a.satellites != b.satellites || a.batteryPercent != b.batteryPercent;
}

static uint16_t readU16(const uint8_t* p) { return (uint16_t)p[0] | ((uint16_t)p[1] << 8); }

static void publishSnapshot() {
  lastState = makeState();
  ble.publishState(lastState);
  PositionPacket pos;
  if (gps.fillPosition(pos)) ble.publishPosition(pos);
  ble.publishBattery(battery.percent());
}

// ------------------------------------------------------- command router ----
static void onCommand(Command cmd, uint8_t seq, const uint8_t* payload, uint8_t len) {
#if DEBUG_LOG
  Serial.print(F("[cmd] 0x"));
  Serial.print((uint8_t)cmd, HEX);
  Serial.print(F(" seq "));
  Serial.println(seq);
#endif
  switch (cmd) {
    case Command::PING:
      ble.respond(cmd, seq, Status::OK, payload, len);
      break;

    case Command::GET_INFO: {
      InfoPacket info = makeInfo();
      ble.respond(cmd, seq, Status::OK, &info, sizeof(info));
      break;
    }

    case Command::GET_STATE: {
      StatePacket s = makeState();
      ble.respond(cmd, seq, Status::OK, &s, sizeof(s));
      lastState = s;
      ble.publishState(s);
      break;
    }

    case Command::GET_POSITION: {
      PositionPacket p;
      if (gps.fillPosition(p)) {
        ble.publishPosition(p);
        ble.respond(cmd, seq, Status::OK);
      } else {
        ble.respond(cmd, seq, Status::NO_FIX);
      }
      break;
    }

    case Command::GPS_START:
      if (gps.running()) { ble.respond(cmd, seq, Status::INVALID_STATE); break; }
      gps.start();
      ble.respond(cmd, seq, Status::OK);
      break;

    case Command::GPS_STOP:
      if (!gps.running()) { ble.respond(cmd, seq, Status::INVALID_STATE); break; }
      gps.stop();
      ble.respond(cmd, seq, Status::OK);
      break;

    case Command::GPS_RESTART:
      gps.restart();
      ble.respond(cmd, seq, Status::OK);
      break;

    case Command::SET_UPDATE_INTERVAL: {
      if (len != 2) { ble.respond(cmd, seq, Status::INVALID_LENGTH); break; }
      uint16_t v = readU16(payload);
      if (v < MIN_UPDATE_INTERVAL_MS || v > MAX_UPDATE_INTERVAL_MS) {
        ble.respond(cmd, seq, Status::INVALID_VALUE);
        break;
      }
      updateIntervalMs = v;
      ble.respond(cmd, seq, Status::OK);
      break;
    }

    case Command::SET_SEARCH_TIMEOUT:
      if (len != 2) { ble.respond(cmd, seq, Status::INVALID_LENGTH); break; }
      gps.setSearchTimeout(readU16(payload));
      ble.respond(cmd, seq, Status::OK);
      break;

    case Command::GET_SETTINGS: {
      SettingsPacket s = makeSettings();
      ble.respond(cmd, seq, Status::OK, &s, sizeof(s));
      break;
    }

    default:
      ble.respond(cmd, seq, Status::UNKNOWN_COMMAND);
      break;
  }
}

// ----------------------------------------------------------- status LED ----
// solid = fix, slow blink = searching, fast blink = error/timeout, off = idle
static void updateLed() {
#if STATUS_LED_ENABLED
  const uint32_t t = millis();
  bool on = false;
  if (!bleReady) {
    on = (t / 100) % 2;
  } else {
    switch (gps.state()) {
      case DeviceState::FIX_ACQUIRED: on = true; break;
      case DeviceState::GPS_STARTING:
      case DeviceState::SEARCHING:
      case DeviceState::FIX_LOST: on = (t / 500) % 2; break;
      case DeviceState::SEARCH_TIMEOUT:
      case DeviceState::ERROR: on = (t / 150) % 2; break;
      default: on = false; break;
    }
  }
  digitalWrite(STATUS_LED_PIN, on ? HIGH : LOW);
#endif
}

// ---------------------------------------------------------------- main -----
void setup() {
  Serial.begin(DEBUG_SERIAL_BAUD);
#if STATUS_LED_ENABLED
  pinMode(STATUS_LED_PIN, OUTPUT);
#endif
  battery.begin();
  gps.begin(GPS_SERIAL, GPS_BAUD, GPS_ENABLE_PIN, GPS_ENABLE_ACTIVE);

  bleReady = ble.begin(makeInfo(), onCommand);
  if (!bleReady) {
#if DEBUG_LOG
    Serial.println(F("[ble] init FAILED (error BLE_INIT_FAILED), retrying every 5 s"));
#endif
  }

  if (GPS_AUTO_START) gps.start();
}

void loop() {
  static uint32_t lastBleRetryMs = 0;
  if (!bleReady) {
    // Without BLE the app can't see anything; keep retrying, LED blinks fast.
    if (millis() - lastBleRetryMs > 5000) {
      lastBleRetryMs = millis();
      bleReady = ble.begin(makeInfo(), onCommand);
    }
  } else {
    ble.poll();
  }

  gps.update();
  battery.update();
  updateLed();

  if (!bleReady) return;

  const uint32_t now = millis();
  StatePacket s = makeState();

  if (ble.takeSyncRequest()) {
    // A client just connected/subscribed: give it the full picture at once.
    publishSnapshot();
    lastPublishMs = now;
  } else if (significantChange(s, lastState)) {
    lastState = s;
    ble.publishState(s);  // instant state transitions, no waiting for the tick
  } else if (now - lastPublishMs >= updateIntervalMs) {
    lastPublishMs = now;
    publishSnapshot();
  }
}
