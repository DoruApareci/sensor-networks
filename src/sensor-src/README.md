# sensor-src: GPS sensor node with a BLE backend

This is the Arduino firmware for the GPS sensor. The board reads a serial GPS module and acts as a small **BLE backend** for the mobile app (`src/mobile-app`):

- It **advertises** a custom GATT service. After a disconnect it starts advertising again right away, so the app can reconnect on its own.
- The app calls **commands** (the "endpoints") by writing to the *Command* characteristic. Every command gets an answer on the *Response* characteristic.
- The board **pushes** its state (booting, searching satellites, fix, errors and so on), the position and the battery level as notifications. The app never has to poll.

The single source of truth for the protocol is [`protocol.h`](protocol.h). This README describes the same contract for the app developers.

---

## Hardware & build

| Item | Default (edit in [`config.h`](config.h)) |
|---|---|
| Board | Any board supported by **ArduinoBLE**: Nano 33 BLE / BLE Sense, Nano 33 IoT, Nano RP2040 Connect, UNO R4 WiFi |
| GPS | NMEA UART module (NEO-6M / NEO-M8N / ATGM336H…) on `Serial1` at 9600 baud |
| GPS wiring | GPS **TX → D0 (RX)**, GPS RX → D1 (TX), VCC → 3.3 V (or 5 V if the module has a regulator), GND → GND |
| GPS power switch | optional, `GPS_ENABLE_PIN` (−1 = not used) |
| Battery | optional resistor divider on `A0` (`BATTERY_ENABLED 1`) |
| Status LED | `LED_BUILTIN`: solid = fix, slow blink = searching, fast blink = error/timeout, off = idle |

> **Assumptions to confirm:** the board model, the GPS module and the wiring above were not given yet. They are guesses based on the libraries installed in the Arduino IDE (ArduinoBLE 2.1.1, TinyGPSPlus 1.0.3). If your hardware differs, change only `config.h`.

**Libraries** (Library Manager): `ArduinoBLE`, `TinyGPSPlus` (by Mikal Hart).

**Build:** open `src/sensor-src/sensor-src.ino` in the Arduino IDE, select the board and upload. The USB serial monitor (115200 baud) logs state changes, connections and commands.

### Source layout

| File | Role |
|---|---|
| `sensor-src.ino` | setup/loop, command router ("controller"), publish scheduling, status LED |
| `protocol.h` | BLE contract: UUIDs, enums, packet structs |
| `ble_backend.*` | GATT server, advertising, auto re-advertise, command dispatch, notifications |
| `gps_manager.*` | GPS UART + TinyGPSPlus parsing + GPS state machine |
| `battery.h` | optional battery gauge |
| `config.h` | pins, timings, feature switches |

---

## BLE protocol (v1)

All multi-byte values are **little-endian**. Every packet is **at most 20 bytes**, so it fits in one notification at the default MTU (23). The app does not need an MTU request.

### Advertising & connection

- Local name: `GPS-Sensor-XXXX`, where `XXXX` is the last 4 hex digits of the BLE MAC.
- The advertising data contains the GPS service UUID. **The app should scan with a filter on that UUID**, not on the name.
- After a disconnect (out of range, app killed and so on), the sensor starts advertising again right away.
- **Automatic connection, app side (recommended):** remember the device id of the last connected sensor. On start, and after any disconnect, scan with the service filter, connect to the remembered id (or the first match when none is remembered), discover services, then subscribe to *Response*, *State* and *Position*.
- When a client connects or subscribes, the sensor sends a **full snapshot** at once (State + Position, when a fix exists), so the UI fills in without waiting for the next tick.

### GATT layout

Service **GPS** `f70e0001-c6eb-42d0-bc9c-45beae5bf039`

| Characteristic | UUID | Props | Payload |
|---|---|---|---|
| Info | `f70e0002-c6eb-42d0-bc9c-45beae5bf039` | read | `InfoPacket` (8 B) |
| Command | `f70e0003-c6eb-42d0-bc9c-45beae5bf039` | write, write-no-resp | `[cmd u8][seq u8][payload 0..18]` |
| Response | `f70e0004-c6eb-42d0-bc9c-45beae5bf039` | notify | `[cmd u8][seq u8][status u8][payload 0..17]` |
| State | `f70e0005-c6eb-42d0-bc9c-45beae5bf039` | read, notify | `StatePacket` (16 B) |
| Position | `f70e0006-c6eb-42d0-bc9c-45beae5bf039` | read, notify | `PositionPacket` (20 B) |

Standard services are exposed too:
- **Device Information** `180A`: Manufacturer `2A29`, Model `2A24`, Firmware revision `2A26` (strings).
- **Battery** `180F` / Battery Level `2A19` (0–100 %, read + notify). This one is only present when `BATTERY_ENABLED` is set.

### Request/response ("endpoints")

The app writes a **Command** packet with a `seq` number it chooses (for example an incrementing counter). The sensor answers on **Response** with the same `cmd` and `seq`, plus a `status`. So the app can match each answer to its request, like an HTTP request id. If no answer arrives within about 2 s, the app should treat it as a timeout.

| Cmd | Name | Request payload | Response payload (status OK) |
|---|---|---|---|
| `0x01` | PING | any bytes (≤ 17) | same bytes echoed |
| `0x02` | GET_INFO | – | `InfoPacket` |
| `0x03` | GET_STATE | – | `StatePacket` (State is re-notified too) |
| `0x04` | GET_POSITION | – | none. Position is re-notified. Status `NO_FIX` if there is no valid fix |
| `0x10` | GPS_START | – | – (`INVALID_STATE` if already running) |
| `0x11` | GPS_STOP | – | – (`INVALID_STATE` if already stopped) |
| `0x12` | GPS_RESTART | – | – (resets the search timer) |
| `0x20` | SET_UPDATE_INTERVAL | `u16` ms, 200…60000 | – |
| `0x21` | SET_SEARCH_TIMEOUT | `u16` s, 0 = never | – |
| `0x22` | GET_SETTINGS | – | `SettingsPacket` |

**Status codes:** `0` OK · `1` UNKNOWN_COMMAND · `2` INVALID_LENGTH · `3` INVALID_VALUE · `4` INVALID_STATE · `5` NO_FIX.

Settings live in RAM only. They reset to the `config.h` defaults on reboot.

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

`StatePacket.error`: `0` NONE · `1` GPS_NOT_RESPONDING (check wiring and power) · `2` GPS_BAD_DATA (bytes arrive but no valid NMEA, usually the wrong baud rate) · `3` FIX_TIMEOUT · `4` BLE_INIT_FAILED (only on the serial log and the LED, since the app cannot connect).

**Connection states belong to the app.** While the sensor is not connected, it cannot tell the app anything. So the full UI flow combines the app's own BLE state with the sensor state:

| App BLE state | Sensor state | UI |
|---|---|---|
| Bluetooth off / no permission | – | "Enable Bluetooth" |
| Scanning | – | "Looking for sensor…" |
| Connecting / discovering / subscribing | – | "Connecting…" |
| Connected | BOOTING / GPS_STARTING | Loading |
| Connected | SEARCHING / FIX_LOST | Searching satellites |
| Connected | FIX_ACQUIRED | Success |
| Connected | SEARCH_TIMEOUT / ERROR | Failure (with reason) |
| Disconnected (was connected) | – | "Reconnecting…" (auto) |

### Packets

**StatePacket** (16 B). Notified at once on any change of state, error, flags, satellites or battery, and every `updateInterval` as a heartbeat.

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

**PositionPacket** (20 B). Notified every `updateInterval` only while there is a valid fix.

| Off | Type | Field | Notes |
|---|---|---|---|
| 0 | i32 | latE7 | degrees × 1e7 |
| 4 | i32 | lonE7 | degrees × 1e7 |
| 8 | i32 | altitudeCm | m × 100 above MSL (valid if flag bit3) |
| 12 | u16 | speedCmS | ground speed, cm/s |
| 14 | u16 | courseCdeg | course over ground, ° × 100 |
| 16 | u32 | unixTime | UTC seconds, 0 = unknown |

**InfoPacket** (8 B): `protocolVersion u8, fwMajor u8, fwMinor u8, fwPatch u8, boardId u8 (0 unknown, 1 Nano 33 BLE, 2 Nano 33 IoT, 3 UNO R4 WiFi, 4 Nano RP2040), capabilities u16 (bit0 battery, bit1 GPS power control), reserved u8`.

**SettingsPacket** (5 B): `updateIntervalMs u16, searchTimeoutS u16, gpsAutoStart u8`.

### Example exchange

```
App  → Command   02 07                      GET_INFO, seq 7
Dev  → Response  02 07 00 01 00 01 00 01 00 00 00
                 cmd seq OK  proto=1 fw=0.1.0 board=1 caps=0
App  → Command   20 08 F4 01                SET_UPDATE_INTERVAL 500 ms, seq 8
Dev  → Response  20 08 00                   OK
Dev  → State     03 00 03 05 ...            SEARCHING, 5 satellites
Dev  → State     04 00 1F 07 ...            FIX_ACQUIRED, 7 satellites
Dev  → Position  ...                        every 500 ms
```

### Versioning

Clients must check `InfoPacket.protocolVersion`. New commands, states or fields will be **appended** (new enum values, or bytes added to the end of a packet), so the app should ignore unknown values and trailing bytes. A breaking change bumps `PROTOCOL_VERSION`.
