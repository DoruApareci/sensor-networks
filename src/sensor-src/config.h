#pragma once
// =============================================================================
//  sensor-src : hardware & behaviour configuration
//  Everything board/wiring specific lives here. Edit this file, not the logic.
// =============================================================================
//
//  ASSUMPTIONS (to be confirmed):
//   - Board with ArduinoBLE support: Nano 33 BLE / BLE Sense, Nano 33 IoT,
//     Nano RP2040 Connect, UNO R4 WiFi, Nano ESP32 is NOT supported by ArduinoBLE.
//   - GPS module talks NMEA over UART (NEO-6M / NEO-M8N / ATGM336H ...),
//     wired to the board's hardware Serial1 (pins D0=RX, D1=TX), 9600 baud.
//   - Battery measured through a resistor divider on an analog pin (optional).

// ----------------------------------------------------------------- firmware --
#define FW_VERSION_MAJOR 0
#define FW_VERSION_MINOR 1
#define FW_VERSION_PATCH 0

// BLE advertised name prefix. The last 4 hex digits of the BLE MAC are appended
// so several sensors can be told apart: "GPS-Sensor-A1B2".
#define DEVICE_NAME_PREFIX "GPS-Sensor"
#define MANUFACTURER_NAME  "sensor-networks"
#define MODEL_NAME         "GPS-BLE-Node"

// ---------------------------------------------------------------------- GPS --
#define GPS_SERIAL Serial1          // UART the GPS TX pin is wired to
#define GPS_BAUD   9600             // NEO-6M/M8N factory default
#define GPS_ENABLE_PIN -1           // pin driving GPS power/EN (-1 = not wired)
#define GPS_ENABLE_ACTIVE HIGH      // level that powers the module on

#define GPS_AUTO_START 1            // start searching satellites at boot
#define GPS_NO_DATA_TIMEOUT_MS 5000 // no NMEA bytes for this long -> GPS_NOT_RESPONDING
#define GPS_FIX_STALE_MS 3000       // location older than this -> fix lost
#define GPS_DEFAULT_SEARCH_TIMEOUT_S 300  // searching longer -> SEARCH_TIMEOUT (0 = never)

// ------------------------------------------------------------------ battery --
#define BATTERY_ENABLED 0           // 1 when a divider is wired to BATTERY_PIN
#define BATTERY_PIN A0
#define BATTERY_DIVIDER_RATIO 2.0f  // Vbat = Vpin * ratio (100k/100k divider = 2)
#define BATTERY_ADC_REF_V 3.3f
#define BATTERY_ADC_BITS 12
#define BATTERY_EMPTY_V 3.30f       // 0 %   (1S Li-ion)
#define BATTERY_FULL_V  4.20f       // 100 %
#define BATTERY_LOW_PERCENT 15      // sets FLAG_LOW_BATTERY below this
#define BATTERY_SAMPLE_MS 2000

// --------------------------------------------------------------- BLE timing --
#define DEFAULT_UPDATE_INTERVAL_MS 1000   // state heartbeat + position push period
#define MIN_UPDATE_INTERVAL_MS 200
#define MAX_UPDATE_INTERVAL_MS 60000

// ---------------------------------------------------------------- status LED --
#define STATUS_LED_PIN LED_BUILTIN
#define STATUS_LED_ENABLED 1

// ------------------------------------------------------------------- debug --
#define DEBUG_SERIAL_BAUD 115200
#define DEBUG_LOG 1                 // print state changes to USB Serial
