# Notes for agents working on sensor-networks

## Project
GPS sensor node (Arduino) + mobile app talking over BLE.
- `src/sensor-src/`: Arduino firmware. The board acts as a BLE "backend": command endpoints, state/position notifications, automatic re-advertising.
- `src/mobile-app/`: BLE client app, not started yet. Its requirements will come later.

The BLE contract is `src/sensor-src/protocol.h` (code) and `src/sensor-src/README.md` ("BLE protocol" section, for humans). **Change both together.**

## Protocol invariants (do not break)
- Little-endian. Every packet is 20 bytes or less, so it fits one notification at the default MTU 23 without an MTU request.
- Only append: new enum values, new commands, new bytes at the end of a packet. Bump `PROTOCOL_VERSION` on a breaking change.
- Commands go `[cmd][seq][payload]` → response `[cmd][seq][status][payload]`. Every command must answer exactly once.
- The state machine lives in `gps_manager.cpp`. The command router and the publish scheduling live in `sensor-src.ino`.

## Findings from the first investigation (2026-12-09)
- The repo lives on Oleg's Windows PC at `C:\Users\TUF\Desktop\GPS bt\sensor-networks`. Remote: `github.com/DoruApareci/sensor-networks`, branch `main`.
- **No earlier GPS sketch existed.** `Documents\Arduino` holds unrelated projects (filament dryer, LED strips, thermistor test). The firmware was written from scratch.
- Arduino libraries installed on that PC (`Documents\Arduino\libraries`): **ArduinoBLE 2.1.1, TinyGPSPlus 1.0.3**, plus Adafruit GFX/BusIO/TouchScreen/Unified Sensor, Arduino_SpiNINA, DHT, FastLED, MCUFRIEND_kbv, PID_v1_bc, XPT2046, PCA9685 and others. They are not needed here.
- ArduinoBLE and Arduino_SpiNINA being installed hints at a Nano 33 IoT / Nano 33 BLE class board.
- **Hardware is not confirmed yet.** Assumed: an ArduinoBLE board, an NMEA GPS (NEO-6M type) on `Serial1` at 9600 baud, no battery divider. Everything hardware-specific is in `config.h`. Ask Oleg for the board and GPS module before tuning pins.
- Include `<TinyGPS++.h>`, not `<TinyGPSPlus.h>`. The first exists in every library version.
- `BLEStringCharacteristic::writeValue(String)` hides the base overloads. Pass strings, not buffers.

## Build / verification
- The real build happens in the Arduino IDE on Oleg's PC. Open `src/sensor-src/sensor-src.ino`, select the board, then Verify/Upload.
- Cloud agents cannot download the Arduino toolchain (the network blocks downloads.arduino.cc). For a quick syntax check without hardware, use `tools/host-check/` (see its README). It compiles the sketch with host g++ against stub Arduino/ArduinoBLE headers and the real TinyGPSPlus sources. It catches typos and type errors, but it does not replace a board build.
- Not yet tested on hardware.

## Working rules
- Ask Oleg before pushing or opening a PR. Local commits are fine when he asks for them.
- Commits are small, with short imperative messages.
- Line endings are normalized by `.gitattributes` (LF in the repo).
