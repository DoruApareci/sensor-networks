#pragma once
// =============================================================================
//  BLE protocol contract between the sensor (this firmware) and the mobile app.
//  Keep this file and README.md ("BLE protocol" section) in sync.
//  All multi-byte fields are little-endian. All packets are <= 20 bytes so they
//  fit in one notification at the default ATT MTU (23).
// =============================================================================
#include <stdint.h>

namespace proto {

constexpr uint8_t PROTOCOL_VERSION = 1;

// ------------------------------------------------------------------- UUIDs --
// Base: f70eXXXX-c6eb-42d0-bc9c-45beae5bf039
#define GPS_SERVICE_UUID        "f70e0001-c6eb-42d0-bc9c-45beae5bf039"
#define CHAR_INFO_UUID          "f70e0002-c6eb-42d0-bc9c-45beae5bf039"  // read
#define CHAR_COMMAND_UUID       "f70e0003-c6eb-42d0-bc9c-45beae5bf039"  // write, write w/o resp
#define CHAR_RESPONSE_UUID      "f70e0004-c6eb-42d0-bc9c-45beae5bf039"  // notify
#define CHAR_STATE_UUID         "f70e0005-c6eb-42d0-bc9c-45beae5bf039"  // read, notify
#define CHAR_POSITION_UUID      "f70e0006-c6eb-42d0-bc9c-45beae5bf039"  // read, notify

// Standard SIG services also exposed
#define BATTERY_SERVICE_UUID    "180F"
#define BATTERY_LEVEL_UUID      "2A19"
#define DEVICE_INFO_SERVICE_UUID "180A"
#define MANUFACTURER_NAME_UUID  "2A29"
#define MODEL_NUMBER_UUID       "2A24"
#define FIRMWARE_REV_UUID       "2A26"

// ------------------------------------------------------------ device state --
enum class DeviceState : uint8_t {
  BOOTING        = 0,  // firmware initialising
  IDLE           = 1,  // GPS stopped (GPS_STOP or auto-start off)
  GPS_STARTING   = 2,  // GPS powered, waiting for the first NMEA data
  SEARCHING      = 3,  // GPS talks, no fix yet (searching satellites)
  FIX_ACQUIRED   = 4,  // valid, fresh position  -> "success"
  FIX_LOST       = 5,  // had a fix, lost it, searching again
  SEARCH_TIMEOUT = 6,  // no fix within search timeout (still searching in background)
  ERROR          = 7,  // blocking failure, see ErrorCode
};

enum class ErrorCode : uint8_t {
  NONE               = 0,
  GPS_NOT_RESPONDING = 1,  // no bytes on the GPS UART (wiring / power / module dead)
  GPS_BAD_DATA       = 2,  // bytes arrive but no valid NMEA sentence (wrong baud?)
  FIX_TIMEOUT        = 3,  // goes with SEARCH_TIMEOUT
  BLE_INIT_FAILED    = 4,  // only visible on the serial log / LED, app can't see it
};

// State flags (bit mask)
enum StateFlags : uint8_t {
  FLAG_GPS_POWERED    = 1 << 0,
  FLAG_GPS_DATA       = 1 << 1,  // NMEA sentences are being received
  FLAG_LOCATION_VALID = 1 << 2,
  FLAG_ALTITUDE_VALID = 1 << 3,
  FLAG_TIME_VALID     = 1 << 4,
  FLAG_LOW_BATTERY    = 1 << 5,
  FLAG_BATTERY_KNOWN  = 1 << 6,
};

// ---------------------------------------------------------------- commands --
// Command packet  (app -> sensor, CHAR_COMMAND): [cmd u8][seq u8][payload 0..18]
// Response packet (sensor -> app, CHAR_RESPONSE): [cmd u8][seq u8][status u8][payload 0..17]
enum class Command : uint8_t {
  PING                = 0x01,  // payload: any bytes, echoed back
  GET_INFO            = 0x02,  // resp payload: InfoPacket
  GET_STATE           = 0x03,  // resp payload: StatePacket (also re-notifies State)
  GET_POSITION        = 0x04,  // status OK + Position re-notified, or status NO_FIX
                               // (PositionPacket is 20 B, too big for a response)
  GPS_START           = 0x10,
  GPS_STOP            = 0x11,
  GPS_RESTART         = 0x12,  // stop + start, resets search timer
  SET_UPDATE_INTERVAL = 0x20,  // payload: u16 ms (200..60000)
  SET_SEARCH_TIMEOUT  = 0x21,  // payload: u16 s (0 = never time out)
  GET_SETTINGS        = 0x22,  // resp payload: SettingsPacket
};

enum class Status : uint8_t {
  OK              = 0,
  UNKNOWN_COMMAND = 1,
  INVALID_LENGTH  = 2,
  INVALID_VALUE   = 3,
  INVALID_STATE   = 4,  // e.g. GPS_STOP when already stopped
  NO_FIX          = 5,
};

enum class BoardId : uint8_t {
  UNKNOWN          = 0,
  NANO_33_BLE      = 1,
  NANO_33_IOT      = 2,
  UNO_R4_WIFI      = 3,
  NANO_RP2040      = 4,
};

// ----------------------------------------------------------------- packets --
#pragma pack(push, 1)

struct InfoPacket {            // 8 bytes
  uint8_t  protocolVersion;
  uint8_t  fwMajor, fwMinor, fwPatch;
  uint8_t  boardId;            // BoardId
  uint16_t capabilities;       // bit0 battery, bit1 gps power control
  uint8_t  reserved;
};

struct StatePacket {           // 16 bytes
  uint8_t  state;              // DeviceState
  uint8_t  error;              // ErrorCode
  uint8_t  flags;              // StateFlags
  uint8_t  satellites;         // satellites used in fix (0 if unknown)
  uint16_t hdopX100;           // HDOP * 100, 0xFFFF = unknown
  uint8_t  batteryPercent;     // 0..100, 0xFF = unknown
  uint8_t  reserved;
  uint16_t searchSeconds;      // seconds since search started (0 when fixed/idle)
  uint16_t fixAgeSeconds;      // seconds since last valid fix, 0xFFFF = never
  uint32_t uptimeSeconds;
};

struct PositionPacket {        // 20 bytes
  int32_t  latE7;              // degrees * 1e7
  int32_t  lonE7;              // degrees * 1e7
  int32_t  altitudeCm;         // metres above MSL * 100
  uint16_t speedCmS;           // ground speed cm/s
  uint16_t courseCdeg;         // course over ground, degrees * 100
  uint32_t unixTime;           // UTC seconds since 1970, 0 = unknown
};

struct SettingsPacket {        // 5 bytes
  uint16_t updateIntervalMs;
  uint16_t searchTimeoutS;
  uint8_t  gpsAutoStart;
};

#pragma pack(pop)

static_assert(sizeof(InfoPacket) == 8, "InfoPacket size");
static_assert(sizeof(StatePacket) == 16, "StatePacket size");
static_assert(sizeof(PositionPacket) == 20, "PositionPacket size");
static_assert(sizeof(SettingsPacket) == 5, "SettingsPacket size");

constexpr uint8_t MAX_PACKET = 20;
constexpr uint8_t CMD_HEADER = 2;
constexpr uint8_t RESP_HEADER = 3;

}  // namespace proto
