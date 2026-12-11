# Notes for agents working on sensor-networks

## Project
GPS sensor node (Arduino Nano + GPS + HC-05) + mobile app talking over Classic Bluetooth (SPP).
- `src/sensor-src/`: Arduino firmware. The board acts as a "backend": command endpoints (request/response frames) and pushed state/position frames.
- `src/mobile-app/`: GPS Field, .NET MAUI 11 Android/Windows client using InTheHand.Net.Bluetooth for HC-05/RFCOMM and protocol v2. It implements framed SPP, CRC, 600 ms retries (four attempts, same sequence), GET_STATE on connect and an 8 s keepalive. Select from paired devices in the app; initial pairing opens OS Bluetooth settings. See its README for build commands and coverage. End-to-end testing with the real board is still required.
- UI: white/blue, permission requests only from Settings; phone location is opt-in and foreground-only. Satellite sky view consumes additive SPP frame 0x05 (capability bit2, firmware 0.3.0), with atomic chunk assembly and 5 s freshness.
- `tools/bt-client/gps_client.py`: stdlib-only PC client and reference framing code (`--selftest` needs no hardware).

The contract is `src/sensor-src/protocol.h` (code) and `src/sensor-src/README.md` ("Protocol" section, for humans). **Change both together.**

## Protocol invariants (do not break)
- Little-endian. Every packet is 20 bytes or less. Frames: `[0xA5][type][len][payload][crc8]`, CRC-8 poly 0x07 init 0 over type+len+payload.
- Only append: new enum values, new commands, new frame types, new bytes at the end of a packet. Bump `PROTOCOL_VERSION` on a breaking change (v1 = BLE GATT, v2 = framed SPP).
- Commands go `[cmd][seq][payload]` → response `[cmd][seq][status][payload]`. Every command received must answer exactly once.
- The state machine lives in `gps_manager.cpp`. The command router and the publish scheduling live in `sensor-src.ino`. Framing and the receive time-sharing live in `bt_link.cpp`.

## Hardware (confirmed on the board, 2026-12-09)
- **Arduino Nano clone**: ATmega328P, CH340 USB (VID 1A86 / PID 7523), on `COM5`, listed as "Unknown" by `arduino-cli board list`. FQBN `arduino:avr:nano` (the new bootloader works; `arduino:avr:nano:cpu=atmega328old` is the fallback).
- **GPS** NMEA at 9600: GPS TXD → **D2**. D3 goes to GPS RXD and is unused (kept as INPUT). The old sketch's comment says it the other way round; a pin probe showed D2 carries the NMEA.
- **HC-05 / ZS-040** Classic Bluetooth at 38400: TXD → **D10**, RXD ← **D11** through a divider. No STATE pin wired. It is not BLE, so **no iOS**: the app supports Android and Windows SPP (UUID `00001101-0000-1000-8000-00805F9B34FB`).
- **Decision (Oleg, 2026-12-09): keep this hardware.** Protocol v2 = the v1 packets, commands and states over framed SPP instead of GATT. The BLE code is in git history (`ble_backend.*`, commit `b61a4e4`).
- Both radios use SoftwareSerial, and on AVR SoftwareSerial receives on one port at a time. `bt_link.cpp` listens to the GPS during its 1 Hz burst, then to the phone until 60 ms before the next burst (~67 % of the time; measured 7/7 NMEA sentences per second, 0 bad after start-up). Commands sent during a GPS window are lost, so the app must retry (600 ms timeout, same seq). Moving GPS TXD to D0 would remove this; Oleg chose not to rewire.
- Pin probe method: all pins INPUT, count edges for 2 s per pin. An NMEA line shows many edges, HC-05 TXD a steady HIGH, the divider pin a LOW.

## Findings from the investigation (2026-12-09)
- The repo lives on Oleg's Windows PC at `C:\Users\TUF\Desktop\GPS bt\sensor-networks`. Remote: `github.com/DoruApareci/sensor-networks`, branch `main`.
- Oleg's earlier working GPS sketch is outside the repo: `C:\Users\TUF\Desktop\add-in blender\gps_navigator\arduino\gps_bt\gps_bt.ino`. It sends one `;`-separated text line per second over the HC-05.
- `Documents\Arduino` holds unrelated projects (filament dryer, LED strips, thermistor test). Libraries installed there include **TinyGPSPlus 1.0.3** and ArduinoBLE 2.1.1 (ArduinoBLE is not used any more, and its presence was a false lead to a BLE board).
- Include `<TinyGPS++.h>`, not `<TinyGPSPlus.h>`. The first exists in every library version.
- On AVR `double` is a 32-bit float: build lat/lon E7 from `rawLat()/rawLng()`, not `lat() * 1e7`.

## Build / verification
- arduino-cli is not on PATH on Oleg's PC. Use the one bundled with the IDE: `C:\Program Files\Arduino IDE\resources\app\lib\backend\resources\arduino-cli.exe` (v1.6.0, core `arduino:avr` 1.8.8, sketchbook `Documents\Arduino`).
  - `compile --fqbn arduino:avr:nano src/sensor-src`
  - `upload -p COM5 --fqbn arduino:avr:nano src/sensor-src`
  - Debug log: COM5 at 115200 (for example PowerShell `System.IO.Ports.SerialPort`). Set `DEBUG_LINK_STATS 1` in `config.h` for NMEA and link statistics.
- v0.2.0 uses about 13 KB flash and 660 B of the 2 KB RAM. Keep strings in `F()` and buffers small.
- The PC has no pyserial and no host g++. It has Bluetooth, but the HC-05 is not paired with it yet.
- Cloud agents cannot download the Arduino toolchain (the network blocks downloads.arduino.cc). For a quick syntax check without hardware, use `tools/host-check/` (see its README). It compiles the sketch with host g++ against stub Arduino/SoftwareSerial headers and the real TinyGPSPlus sources. It catches typos and type errors, but it does not replace a board build.
- Tested on hardware 2026-12-09: boots, and the GPS goes BOOTING → IDLE → GPS_STARTING → SEARCHING indoors. The phone side (commands over the HC-05) is not tested end to end yet.

## Working rules
- Ask Oleg before pushing or opening a PR. Local commits are fine when he asks for them.
- Commits are small, with short imperative messages.
- Line endings are normalized by `.gitattributes` (LF in the repo).
