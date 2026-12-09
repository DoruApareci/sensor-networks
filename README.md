# sensor-networks

GPS sensor node plus a mobile app that talk over Bluetooth (HC-05 Classic Bluetooth, SPP).

| Module | Path | Status |
|---|---|---|
| Sensor firmware (Arduino Nano + GPS + HC-05, Bluetooth backend) | [`src/sensor-src`](src/sensor-src) | runs on the real board |
| Mobile app (Android, Bluetooth SPP client) | `src/mobile-app` | planned |
| PC test client / reference framing code | [`tools/bt-client`](tools/bt-client) | |

The protocol between the two (framing, commands, states, packet formats) is documented in [`src/sensor-src/README.md`](src/sensor-src/README.md#protocol-v2).
