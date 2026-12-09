# sensor-networks

GPS sensor node plus a mobile app that talk over Bluetooth Low Energy.

| Module | Path | Status |
|---|---|---|
| Sensor firmware (Arduino, BLE backend) | [`src/sensor-src`](src/sensor-src) | in progress |
| Mobile app (BLE client) | `src/mobile-app` | planned |

The BLE protocol between the two (UUIDs, commands, states, packet formats) is documented in [`src/sensor-src/README.md`](src/sensor-src/README.md#ble-protocol-v1).
