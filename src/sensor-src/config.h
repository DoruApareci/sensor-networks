#pragma once
// =============================================================================
//  sensor-src : hardware & behaviour configuration
//  Everything board/wiring specific lives here. Edit this file, not the logic.
// =============================================================================
//
//  HARDWARE (confirmed 2026-12-09, measured with a pin probe on the real board):
//   - Arduino Nano clone: ATmega328P, CH340 USB chip (FQBN arduino:avr:nano).
//   - GPS module, NMEA at 9600 baud (NEO-6M type):
//       GPS TXD -> D2   (Arduino receives, SoftwareSerial RX)
//       GPS RXD -- D3   (not used: the pin is kept as INPUT, nothing is sent)
//   - HC-05 / ZS-040 Classic Bluetooth module, data mode, 38400 baud:
//       HC-05 TXD -> D10 (Arduino receives)
//       HC-05 RXD <- D11 (Arduino transmits, through a divider: RXD is 3.3 V)
//   - USB Serial (D0/D1) is the debug log at 115200 baud.
//
//  Both radios use SoftwareSerial, and on AVR only ONE SoftwareSerial port can
//  receive at a time. bt_link.cpp time-shares reception: it listens to the GPS
//  during its 1 Hz NMEA burst, then to the phone in the quiet gap after it.

// ----------------------------------------------------------------- firmware --
#define FW_VERSION_MAJOR 0
#define FW_VERSION_MINOR 2
#define FW_VERSION_PATCH 0

// ---------------------------------------------------------------------- GPS --
#define GPS_RX_PIN 2                // Arduino RX  <- GPS TXD
#define GPS_TX_PIN 3                // Arduino TX  -> GPS RXD (unused, left as INPUT)
#define GPS_BAUD   9600             // NEO-6M/M8N factory default
#define GPS_ENABLE_PIN -1           // pin driving GPS power/EN (-1 = not wired)
#define GPS_ENABLE_ACTIVE HIGH      // level that powers the module on

#define GPS_AUTO_START 1            // start searching satellites at boot
#define GPS_NO_DATA_TIMEOUT_MS 5000 // no NMEA bytes for this long -> GPS_NOT_RESPONDING
#define GPS_FIX_STALE_MS 3000       // location older than this -> fix lost
#define GPS_DEFAULT_SEARCH_TIMEOUT_S 300  // searching longer -> SEARCH_TIMEOUT (0 = never)

// ---------------------------------------------------------------- Bluetooth --
#define BT_RX_PIN 10                // Arduino RX  <- HC-05 TXD
#define BT_TX_PIN 11                // Arduino TX  -> HC-05 RXD (via divider)
#define BT_BAUD   38400             // HC-05 data-mode baud (set with AT+UART)
#define BT_STATE_PIN -1             // HC-05 STATE pin (HIGH = connected), -1 = not wired
#define BT_LINK_IDLE_MS 15000       // no app frame for this long -> treat as a new session

// Reception time-sharing (see bt_link.cpp). The GPS sends one burst per second.
#define LINK_GPS_PERIOD_MS   1000   // GPS output period
#define LINK_GPS_GAP_MS      20     // silence that ends a GPS burst
#define LINK_GPS_GUARD_MS    60     // re-listen to the GPS this long before the next burst
#define LINK_GPS_MAX_MS      1300   // max GPS listen time (GPS silent or streaming non-stop)
#define LINK_APP_MIN_MS      150    // shortest phone window
#define LINK_APP_IDLE_MS     700    // phone window when the GPS sent nothing
#define LINK_APP_BYTE_HOLD_MS 15    // keep the phone window open while a frame is arriving

// ------------------------------------------------------------------ battery --
#define BATTERY_ENABLED 0           // 1 when a divider is wired to BATTERY_PIN
#define BATTERY_PIN A0
#define BATTERY_DIVIDER_RATIO 2.0f  // Vbat = Vpin * ratio (100k/100k divider = 2)
#define BATTERY_ADC_REF_V 5.0f      // AVR default reference = VCC
#define BATTERY_ADC_BITS 10         // AVR ADC is 10-bit
#define BATTERY_EMPTY_V 3.30f       // 0 %   (1S Li-ion)
#define BATTERY_FULL_V  4.20f       // 100 %
#define BATTERY_LOW_PERCENT 15      // sets FLAG_LOW_BATTERY below this
#define BATTERY_SAMPLE_MS 2000

// ----------------------------------------------------------- publish timing --
#define DEFAULT_UPDATE_INTERVAL_MS 1000   // state heartbeat + position push period
#define MIN_UPDATE_INTERVAL_MS 200
#define MAX_UPDATE_INTERVAL_MS 60000
#define PUBLISH_SLACK_MS 150              // tolerance: pushes happen in phone windows

// ---------------------------------------------------------------- status LED --
#define STATUS_LED_PIN LED_BUILTIN
#define STATUS_LED_ENABLED 1

// ------------------------------------------------------------------- debug --
#define DEBUG_SERIAL_BAUD 115200
#define DEBUG_LOG 1                 // print state changes to USB Serial
#define DEBUG_LINK_STATS 0          // every 5 s: NMEA ok/bad, share of time listening to the phone
