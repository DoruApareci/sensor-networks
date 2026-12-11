// =============================================================================
//  sensor-src : GPS sensor node exposing a Bluetooth "backend" for the mobile app.
//
//  Hardware: Arduino Nano (ATmega328P) + NMEA GPS + HC-05 Classic Bluetooth.
//  - The HC-05 accepts the phone's SPP connection by itself; the app reconnects
//    automatically (see README). The first valid frame from the app triggers a
//    full snapshot.
//  - The app sends commands ("endpoints") in COMMAND frames and gets answers in
//    RESPONSE frames.
//  - Device state (booting / searching satellites / fix / errors ...) and the
//    position are pushed as STATE / POSITION frames.
//
//  Protocol: see protocol.h and README.md. Wiring/board: see config.h.
//  Libraries: TinyGPSPlus (SoftwareSerial comes with the AVR core).
// =============================================================================
#include <SoftwareSerial.h>
#include "config.h"
#include "protocol.h"
#include "gps_manager.h"
#include "bt_link.h"
#include "battery.h"

using namespace proto;

static SoftwareSerial gpsSerial(GPS_RX_PIN, GPS_TX_PIN);
static SoftwareSerial btSerial(BT_RX_PIN, BT_TX_PIN);

static GpsManager gps;
static BtLink btLink;
static Battery battery;

static uint16_t updateIntervalMs = DEFAULT_UPDATE_INTERVAL_MS;
static uint32_t lastPublishMs = 0;
static StatePacket lastState = {};

// ----------------------------------------------------------- helpers -------
static BoardId detectBoard() {
#if defined(ARDUINO_AVR_NANO) || defined(ARDUINO_AVR_UNO)
  return BoardId::NANO_AVR;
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
  info.capabilities = (BATTERY_ENABLED ? 0x01 : 0) | (GPS_ENABLE_PIN >= 0 ? 0x02 : 0) | 0x04;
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

// A change the app must see at once (not just a counter ticking).
static bool significantChange(const StatePacket& a, const StatePacket& b) {
  return a.state != b.state || a.error != b.error || a.flags != b.flags ||
         a.satellites != b.satellites || a.batteryPercent != b.batteryPercent;
}

static uint16_t readU16(const uint8_t* p) { return (uint16_t)p[0] | ((uint16_t)p[1] << 8); }

static void publishSnapshot() {
  lastState = makeState();
  btLink.sendState(lastState);
  PositionPacket pos;
  if (gps.fillPosition(pos)) btLink.sendPosition(pos);
}

static void publishSky() {
  const SkyTracker& sky = gps.sky();
  const uint8_t chunks = sky.count() ? (sky.count() + SKY_SATS_PER_CHUNK - 1) / SKY_SATS_PER_CHUNK : 1;
  for (uint8_t part = 0; part < chunks; ++part) {
    uint8_t offset = part * SKY_SATS_PER_CHUNK;
    uint8_t count = sky.count() > offset ? sky.count() - offset : 0;
    if (count > SKY_SATS_PER_CHUNK) count = SKY_SATS_PER_CHUNK;
    SatelliteChunkHeader header = {sky.generation(), part, chunks, sky.visible(), sky.flags()};
    btLink.sendSatellites(header, sky.entries() + offset, count);
  }
}

// ------------------------------------------------------- command router ----
// Runs inside an APP window (commands are only received there), so it can
// answer at once.
static void onCommand(Command cmd, uint8_t seq, const uint8_t* payload, uint8_t len) {
#if DEBUG_LOG
  Serial.print(F("[cmd] 0x"));
  Serial.print((uint8_t)cmd, HEX);
  Serial.print(F(" seq "));
  Serial.println(seq);
#endif
  switch (cmd) {
    case Command::PING:
      btLink.respond(cmd, seq, Status::OK, payload, len);
      break;

    case Command::GET_INFO: {
      InfoPacket info = makeInfo();
      btLink.respond(cmd, seq, Status::OK, &info, sizeof(info));
      break;
    }

    case Command::GET_STATE: {
      StatePacket s = makeState();
      btLink.respond(cmd, seq, Status::OK, &s, sizeof(s));
      lastState = s;
      btLink.sendState(s);
      break;
    }

    case Command::GET_POSITION: {
      PositionPacket p;
      if (gps.fillPosition(p)) {
        btLink.sendPosition(p);
        btLink.respond(cmd, seq, Status::OK);
      } else {
        btLink.respond(cmd, seq, Status::NO_FIX);
      }
      break;
    }

    case Command::GPS_START:
      if (gps.running()) { btLink.respond(cmd, seq, Status::INVALID_STATE); break; }
      gps.start();
      btLink.respond(cmd, seq, Status::OK);
      break;

    case Command::GPS_STOP:
      if (!gps.running()) { btLink.respond(cmd, seq, Status::INVALID_STATE); break; }
      gps.stop();
      btLink.respond(cmd, seq, Status::OK);
      break;

    case Command::GPS_RESTART:
      gps.restart();
      btLink.respond(cmd, seq, Status::OK);
      break;

    case Command::SET_UPDATE_INTERVAL: {
      if (len != 2) { btLink.respond(cmd, seq, Status::INVALID_LENGTH); break; }
      uint16_t v = readU16(payload);
      if (v < MIN_UPDATE_INTERVAL_MS || v > MAX_UPDATE_INTERVAL_MS) {
        btLink.respond(cmd, seq, Status::INVALID_VALUE);
        break;
      }
      updateIntervalMs = v;
      btLink.respond(cmd, seq, Status::OK);
      break;
    }

    case Command::SET_SEARCH_TIMEOUT:
      if (len != 2) { btLink.respond(cmd, seq, Status::INVALID_LENGTH); break; }
      gps.setSearchTimeout(readU16(payload));
      btLink.respond(cmd, seq, Status::OK);
      break;

    case Command::GET_SETTINGS: {
      SettingsPacket s = makeSettings();
      btLink.respond(cmd, seq, Status::OK, &s, sizeof(s));
      break;
    }

    default:
      btLink.respond(cmd, seq, Status::UNKNOWN_COMMAND);
      break;
  }
}

// ----------------------------------------------------------- status LED ----
// solid = fix, slow blink = searching, fast blink = error/timeout, off = idle
static void updateLed() {
#if STATUS_LED_ENABLED
  const uint32_t t = millis();
  bool on = false;
  switch (gps.state()) {
    case DeviceState::FIX_ACQUIRED: on = true; break;
    case DeviceState::GPS_STARTING:
    case DeviceState::SEARCHING:
    case DeviceState::FIX_LOST: on = (t / 500) % 2; break;
    case DeviceState::SEARCH_TIMEOUT:
    case DeviceState::ERROR: on = (t / 150) % 2; break;
    default: on = false; break;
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
  btSerial.begin(BT_BAUD);
  gpsSerial.begin(GPS_BAUD);
  pinMode(GPS_TX_PIN, INPUT);  // never drive the GPS RXD (3.3 V input) from 5 V

  battery.begin();
  gps.begin(gpsSerial, GPS_ENABLE_PIN, GPS_ENABLE_ACTIVE);
  btLink.begin(btSerial, gpsSerial, onCommand);

#if DEBUG_LOG
  Serial.print(F("[boot] sensor-src fw "));
  Serial.print(FW_VERSION_MAJOR); Serial.print('.');
  Serial.print(FW_VERSION_MINOR); Serial.print('.');
  Serial.print(FW_VERSION_PATCH);
  Serial.print(F(", protocol v"));
  Serial.print(PROTOCOL_VERSION);
  Serial.print(F(", HC-05 @"));
  Serial.print((uint32_t)BT_BAUD);
  Serial.print(F(", GPS @"));
  Serial.println((uint32_t)GPS_BAUD);
#endif

  if (GPS_AUTO_START) gps.start();
}

void loop() {
  gps.update();
  btLink.update(gps.running(), gps.bytesReceived(), gps.lastByteMs());
  battery.update();
  updateLed();

#if DEBUG_LINK_STATS
  static uint32_t lastStatsMs = 0;
  if (millis() - lastStatsMs >= 5000) {
    lastStatsMs = millis();
    Serial.print(F("[stats] nmea ok ")); Serial.print(gps.sentencesOk());
    Serial.print(F(" bad ")); Serial.print(gps.sentencesBad());
    Serial.print(F(" | sats ")); Serial.print(gps.satellites());
    Serial.print(F(" | phone window ")); Serial.print(btLink.appWindowMs() * 100UL / millis());
    Serial.println(F("% of uptime"));
  }
#endif

  // Transmit only while the receiver listens to the phone, never during a GPS burst.
  if (!btLink.canSend()) return;

  const uint32_t now = millis();
  StatePacket s = makeState();
  static uint8_t lastSkyGeneration = 0xFF;
  static uint32_t lastSkyMs = 0;

  if (btLink.takeSyncRequest()) {
    // The app just (re)appeared: give it the full picture at once.
    publishSnapshot();
    publishSky();
    lastSkyGeneration = gps.sky().generation();
    lastSkyMs = now;
    lastPublishMs = now;
  } else if (significantChange(s, lastState)) {
    lastState = s;
    btLink.sendState(s);  // state transitions go out in the next phone window
  } else if (now - lastPublishMs + PUBLISH_SLACK_MS >= updateIntervalMs) {
    lastPublishMs = now;
    publishSnapshot();
  }
  if (gps.sky().generation() != lastSkyGeneration || now - lastSkyMs >= 3000) {
    publishSky();
    lastSkyGeneration = gps.sky().generation();
    lastSkyMs = now;
  }
}
