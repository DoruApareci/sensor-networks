# sensor-src: GPS sensor node with a Bluetooth backend

This is the Arduino firmware for the GPS sensor. The board reads a serial GPS module and acts as a small **backend** for the mobile app (`src/mobile-app`), over an **HC-05 Classic Bluetooth** module:

- The HC-05 accepts the phone's connection by itself. The app reconnects on its own after a disconnect (see "Connection").
- The app calls **commands** (the "endpoints") by sending COMMAND frames. Every command gets an answer in a RESPONSE frame.
- The board **pushes** its state (booting, searching satellites, fix, errors and so on) and the position. The app never has to poll.

The single source of truth for the protocol is [`protocol.h`](protocol.h). This README describes the same contract for the app developers.

> **History.** Protocol v1 was BLE GATT for an ArduinoBLE board (Nano 33 BLE class). The real hardware is an AVR Nano + HC-05, which has no BLE, so v2 keeps all packets, commands and states of v1 and only changes the transport to framed SPP. The v1 code is in git history (`ble_backend.*`, commit `b61a4e4`).

---

## Hardware & build

| Item | Value (edit in [`config.h`](config.h)) |
|---|---|
| Board | Arduino **Nano** clone, ATmega328P, CH340 USB (FQBN `arduino:avr:nano`) |
| GPS | NMEA UART module (NEO-6M type), 9600 baud |
| GPS wiring | GPS **TXD → D2**, GPS RXD — D3 (not used, the pin stays an input), VCC, GND |
| Bluetooth | **HC-05 / ZS-040**, data mode, **38400** baud |
| BT wiring | HC-05 **TXD → D10**, HC-05 **RXD ← D11 through a divider** (RXD is 3.3 V), VCC 5 V, GND |
| HC-05 STATE pin | optional, `BT_STATE_PIN` (−1 = not wired) |
| Battery | optional resistor divider on `A0` (`BATTERY_ENABLED 1`, 10-bit ADC, 5 V ref) |
| Status LED | `LED_BUILTIN` (D13): solid = fix, slow blink = searching, fast blink = error/timeout, off = idle |
| Debug log | USB Serial, 115200 baud |

The wiring was measured on the real board on 2026-12-09 (pin probe: D2 toggles with NMEA, D10 idles HIGH = HC-05 TXD, D11 reads LOW = divider). Note: the old sketch `gps_bt.ino` had the D2/D3 comment swapped; its code (RX = D2) was right.

**Libraries:** `TinyGPSPlus` (Mikal Hart). `SoftwareSerial` comes with the AVR core.

**Build:** Arduino IDE → board "Arduino Nano", processor "ATmega328P" → Upload. Or with the CLI:

```
arduino-cli compile --fqbn arduino:avr:nano src/sensor-src
arduino-cli upload  --fqbn arduino:avr:nano -p COM5 src/sensor-src
```

(If the upload fails to sync, the clone has the old bootloader: use `arduino:avr:nano:cpu=atmega328old`.) Usage at v0.2.0: about 13 KB flash (43 %), 660 B RAM (32 %).

### Source layout

| File | Role |
|---|---|
| `sensor-src.ino` | setup/loop, command router ("controller"), publish scheduling, status LED |
| `protocol.h` | the contract: framing, enums, packet structs |
| `bt_link.*` | HC-05 link: framing, command dispatch, pushes, **receive time-sharing** |
| `gps_manager.*` | TinyGPSPlus parsing + GPS state machine |
| `sky_tracker.*` | checksum-validated GPS GSV/GSA sky view, fixed buffers |
| `battery.h` | optional battery gauge |
| `config.h` | pins, timings, feature switches |

### Two serial radios on one Nano (important)

The GPS and the HC-05 both use `SoftwareSerial`, and on AVR **only one SoftwareSerial port can receive at a time**. Rewiring is not needed; `bt_link.cpp` time-shares the receiver:

1. **GPS window.** Listen to the GPS until its once-per-second NMEA burst ends (20 ms of silence).
2. **Phone window.** Listen to the phone until 60 ms before the next burst. All transmissions to the phone happen here too, so sending never corrupts GPS data.

Measured on the real board: all 7 NMEA sentences per second received, no checksum errors after start-up, and the phone window is open **about 67 % of the time**. When the GPS is stopped, the phone gets the receiver full time. When the GPS is silent, the phone gets 700 ms of every 2 s.

**Trade-off:** a command the app sends while the sensor listens to the GPS is lost. The app must resend a command that gets no answer (see "Request/response"). Pushes are not affected. To remove this limit you would rewire the GPS TXD to D0 (hardware RX) or the HC-05 to pins 8/9 with AltSoftSerial. With D0, unplug the GPS while uploading.

`DEBUG_LINK_STATS 1` in `config.h` prints NMEA ok/bad counts and the phone-window share every 5 s.

---

## Protocol (v2)

Firmware **0.3.0** adds a satellite sky view from checksum-validated **GPGSV/GPGSA** sentences. This is an additive v2 extension: older clients ignore the new frame type, while existing commands and packet layouts stay unchanged. Wiring and required Arduino libraries are unchanged. The GPS must output GSV and GSA sentences (normally enabled on NEO-6M receivers).

All multi-byte values are **little-endian**. Every packet is **at most 20 bytes**.

### Framing

The HC-05 is a transparent byte pipe (Bluetooth SPP), so packets travel in frames:

```
[0xA5][type u8][len u8][payload: len bytes][crc8]
```

- `crc8`: CRC-8, polynomial `0x07`, init `0x00`, MSB first, no reflection, no final XOR, computed over `type`, `len` and the payload.
- `len` ≤ 20. A receiver that sees a bad length or CRC drops the frame and searches for the next `0xA5`.

| Type | Name | Direction | Payload |
|---|---|---|---|
| `0x01` | COMMAND | app → sensor | `[cmd u8][seq u8][args 0..18]` |
| `0x02` | RESPONSE | sensor → app | `[cmd u8][seq u8][status u8][payload 0..17]` |
| `0x03` | STATE | sensor → app | `StatePacket` (16 B) |
| `0x04` | POSITION | sensor → app | `PositionPacket` (20 B) |
| `0x05` | SATELLITES | sensor → app | 5-byte snapshot header + up to 3 satellite entries (5 B each) |

A reference encoder/decoder in Python is in [`tools/bt-client/gps_client.py`](../../tools/bt-client/gps_client.py) (`--selftest` runs without hardware). Example: GET_INFO with seq 7 is `A5 01 02 02 07 FF`.

### Connection (Classic Bluetooth, Android and Windows)

- The HC-05 is **Classic Bluetooth (SPP)**, not BLE. **iOS cannot use it** (Apple allows SPP only for MFi devices). GPS Field supports **Android and Windows** using RFCOMM.
- **Pair once** in the system's Bluetooth settings. The name is usually `HC-05` and the PIN `1234` (sometimes `0000`). The app opens those settings, then lets the user select the paired module from its own device list. On Windows it connects by MAC and SPP service UUID; no COM-port selection is required.
- **Automatic connection, app side:** remember the MAC of the paired sensor. On start, and after any disconnect, call `createRfcommSocketToServiceRecord(00001101-0000-1000-8000-00805F9B34FB)` on that device and `connect()`, with a back-off retry (1 s, 2 s, 5 s…) while the screen shows "Reconnecting…". No scan is needed for a paired device.
- The HC-05 accepts a connection by itself and the sensor cannot see it (the STATE pin is not wired). The sensor treats the app as **connected after its first valid frame**, and then sends a **full snapshot** (STATE + POSITION when there is a fix). After 15 s without frames from the app, the next frame triggers a new snapshot. So **the app should send `GET_STATE` right after connecting**, and a command at least every 10 s (for example PING) if it wants a snapshot after every reconnect.
- The sensor pushes STATE and POSITION all the time; bytes sent while nobody is connected are dropped by the HC-05.

### Request/response ("endpoints")

The app sends a **COMMAND** frame with a `seq` number it chooses (for example an incrementing counter). The sensor answers with a **RESPONSE** frame with the same `cmd` and `seq`, plus a `status`. So the app can match each answer to its request, like an HTTP request id.

**Timeout and retry (required with this hardware):** the sensor hears the phone only between GPS bursts (~2/3 of the time). If no answer arrives within **600 ms**, resend the same command with the **same seq**; give up after 4 tries (~2.5 s). Every command here is safe to repeat. Answers can arrive in the next phone window, up to about 1 s after the command.

| Cmd | Name | Request payload | Response payload (status OK) |
|---|---|---|---|
| `0x01` | PING | any bytes (≤ 17) | same bytes echoed |
| `0x02` | GET_INFO | – | `InfoPacket` |
| `0x03` | GET_STATE | – | `StatePacket` (a STATE frame is sent too) |
| `0x04` | GET_POSITION | – | none. A POSITION frame is sent. Status `NO_FIX` if there is no valid fix |
| `0x10` | GPS_START | – | – (`INVALID_STATE` if already running) |
| `0x11` | GPS_STOP | – | – (`INVALID_STATE` if already stopped) |
| `0x12` | GPS_RESTART | – | – (resets the search timer) |
| `0x20` | SET_UPDATE_INTERVAL | `u16` ms, 200…60000 | – |
| `0x21` | SET_SEARCH_TIMEOUT | `u16` s, 0 = never | – |
| `0x22` | GET_SETTINGS | – | `SettingsPacket` |

**Status codes:** `0` OK · `1` UNKNOWN_COMMAND · `2` INVALID_LENGTH · `3` INVALID_VALUE · `4` INVALID_STATE · `5` NO_FIX.

A retried GPS_START or GPS_STOP whose first copy was executed answers `INVALID_STATE`; the app can treat that as success.

Settings live in RAM only. They reset to the `config.h` defaults on reboot. The GPS gives a new position once per second, so update intervals below 1000 ms repeat the same position.

### Device state machine

`StatePacket.state`:

| Value | State | Meaning | Suggested UI |
|---|---|---|---|
| 0 | BOOTING | firmware starting | Loading |
| 1 | IDLE | GPS stopped | "GPS off" + Start button |
| 2 | GPS_STARTING | GPS powered, waiting for its first data | Loading / "Starting GPS…" |
| 3 | SEARCHING | GPS works, no fix yet | "Searching satellites… (N sats, t s)" |
| 4 | FIX_ACQUIRED | valid, fresh position | **Success**: show position |
| 5 | FIX_LOST | had a fix, lost it, searching again | Warning + last known position |
| 6 | SEARCH_TIMEOUT | no fix within the search timeout, still searching | **Failure**: "No fix, go outside / clear sky" |
| 7 | ERROR | blocking failure, see `error` | **Failure**: show the error message |

```
BOOTING ─► IDLE ◄──── GPS_STOP ─────────────────────────────┐
             │ GPS_START / auto-start                        │
             ▼                                               │
        GPS_STARTING ── no data 5 s ──► ERROR(GPS_NOT_RESPONDING)
             │ valid NMEA          └──► ERROR(GPS_BAD_DATA) (bytes, but no valid sentence)
             ▼
         SEARCHING ── timeout ──► SEARCH_TIMEOUT ──┐
             │ fix                                 │ fix
             ▼                                     ▼
        FIX_ACQUIRED ◄──── fix ──── FIX_LOST ◄── fix older than 3 s
```

When the GPS data comes back, an ERROR state recovers by itself, so the app does not need to send anything.

`StatePacket.error`: `0` NONE · `1` GPS_NOT_RESPONDING (check wiring and power) · `2` GPS_BAD_DATA (bytes arrive but no valid NMEA, usually the wrong baud rate) · `3` FIX_TIMEOUT · `4` BLE_INIT_FAILED (v1 only, never sent by this firmware).

**Connection states belong to the app.** While the sensor is not connected, it cannot tell the app anything. So the full UI flow combines the app's own Bluetooth state with the sensor state:

| App Bluetooth state | Sensor state | UI |
|---|---|---|
| Bluetooth off / no permission | – | "Enable Bluetooth" |
| Not paired | – | "Pair the sensor" |
| Connecting (RFCOMM connect) | – | "Connecting…" |
| Connected, no frame yet | – | Loading |
| Connected | BOOTING / GPS_STARTING | Loading |
| Connected | SEARCHING / FIX_LOST | Searching satellites |
| Connected | FIX_ACQUIRED | Success |
| Connected | SEARCH_TIMEOUT / ERROR | Failure (with reason) |
| Connected, no STATE frame for 5 s | – | "Sensor not responding" (power / range) |
| Disconnected (was connected) | – | "Reconnecting…" (auto) |

### Packets

**StatePacket** (16 B). Sent at once (in the next phone window, ≤ 1 s) on any change of state, error, flags, satellites or battery, and every `updateInterval` as a heartbeat.

| Off | Type | Field | Notes |
|---|---|---|---|
| 0 | u8 | state | see table above |
| 1 | u8 | error | ErrorCode |
| 2 | u8 | flags | bit0 GPS powered · bit1 GPS data flowing · bit2 location valid · bit3 altitude valid · bit4 time valid · bit5 low battery · bit6 battery known |
| 3 | u8 | satellites | satellites used in the fix |
| 4 | u16 | hdopX100 | HDOP × 100, `0xFFFF` = unknown |
| 6 | u8 | batteryPercent | 0–100, `0xFF` = unknown |
| 7 | u8 | reserved | |
| 8 | u16 | searchSeconds | time spent searching (0 when fixed or idle) |
| 10 | u16 | fixAgeSeconds | seconds since the last valid fix, `0xFFFF` = never |
| 12 | u32 | uptimeSeconds | |

**PositionPacket** (20 B). Sent every `updateInterval` only while there is a valid fix.

| Off | Type | Field | Notes |
|---|---|---|---|
| 0 | i32 | latE7 | degrees × 1e7 |
| 4 | i32 | lonE7 | degrees × 1e7 |
| 8 | i32 | altitudeCm | m × 100 above MSL (valid if flag bit3) |
| 12 | u16 | speedCmS | ground speed, cm/s |
| 14 | u16 | courseCdeg | course over ground, ° × 100 |
| 16 | u32 | unixTime | UTC seconds, 0 = unknown |

**InfoPacket** (8 B): `protocolVersion u8, fwMajor u8, fwMinor u8, fwPatch u8, boardId u8 (0 unknown, 1 Nano 33 BLE, 2 Nano 33 IoT, 3 UNO R4 WiFi, 4 Nano RP2040, 5 Nano AVR + HC-05), capabilities u16 (bit0 battery, bit1 GPS power control, bit2 satellite sky view), reserved u8`.

**SettingsPacket** (5 B): `updateIntervalMs u16, searchTimeoutS u16, gpsAutoStart u8`.

### Example exchange

```
App → A5 01 02 02 07 FF                     COMMAND GET_INFO, seq 7
Dev → A5 02 0B 02 07 00 02 00 02 00 05 00 00 00 <crc>
              RESPONSE cmd seq OK proto=2 fw=0.2.0 board=5 caps=0
Dev → A5 03 10 03 00 03 05 ...              STATE SEARCHING, 5 satellites
Dev → A5 03 10 04 00 1F 07 ...              STATE FIX_ACQUIRED, 7 satellites
Dev → A5 04 14 ...                          POSITION, every update interval
```

### Satellite sky view (firmware 0.3.0)

Each SATELLITES payload starts with:

| Offset | Type | Field |
|---|---|---|
| 0 | u8 | Snapshot ID (wraps at 255) |
| 1 | u8 | Chunk index, starting at 0 |
| 2 | u8 | Chunk count, 1–6 |
| 3 | u8 | Total satellites visible, as reported by GSV |
| 4 | u8 | Flags: bit0 = fresh GSA/used IDs known; bit1 = list truncated; bit2 = fresh, complete GSV data |

The remaining bytes contain 0–3 entries, each:

| Offset within entry | Type | Field |
|---|---|---|
| 0 | u8 | GPS satellite ID / PRN |
| 1 | u8 | Elevation in degrees, 0–90; 255 = unknown |
| 2 | u16 LE | Azimuth in degrees, 0–359; 65535 = unknown |
| 4 | u8 | Bits 0–6: SNR/CN0 in dB-Hz, 0–99; 127 = unknown. Bit7: satellite used in fix |

All chunks of a snapshot share the ID, count, visible count and flags. Non-final chunks contain 3 entries; the last contains the remainder. An empty list is one 5-byte chunk. Clients assemble a whole snapshot before displaying it and discard incomplete sequences. Azimuth is clockwise from true north; elevation 90° is overhead, 0° is the horizon. Distances in a sky plot represent elevation, not orbital distance.

The tracker uses fixed buffers, retains up to **16 GPS satellites**, and marks truncation when more are reported. Only complete GPGSV cycles with valid checksums replace the current list. GPGSA identifies the satellites used in the fix. Blank angles and SNR remain unknown; they are never invented. GSV/GSA data expires after 5 seconds, and stopping/restarting GPS clears the snapshot. Satellite frames are sent in the existing phone windows, on changes and at least every 3 seconds. `InfoPacket.capabilities` bit2 advertises this feature.

This firmware extension is committed for testing on the physical Nano; its new flash/RAM usage and live GSV/GSA output still need board validation.

### Versioning policy

Clients must check `InfoPacket.protocolVersion` (now **2**). New commands, states or fields will be **appended** (new enum values, or bytes added to the end of a packet), so the app should ignore unknown values, unknown frame types and trailing bytes. A breaking change bumps `PROTOCOL_VERSION`.
