# sensor-networks

Proiect pentru disciplina **Rețele de senzori**, Universitatea Ștefan cel Mare din Suceava: receptor GPS pe Arduino și aplicație .NET MAUI pentru Android/Windows.

| Module | Path | Status |
|---|---|---|
| Sensor firmware (Arduino Nano + GPS + HC-05, Bluetooth backend) | [`src/sensor-src`](src/sensor-src) | runs on the real board |
| GPS Field (.NET MAUI 11, Android + Windows) | [`src/mobile-app`](src/mobile-app) | BLE v1 implemented; migration to SPP v2 pending |
| PC test client / reference framing code | [`tools/bt-client`](tools/bt-client) | |

The protocol between the two (framing, commands, states, packet formats) is documented in [`src/sensor-src/README.md`](src/sensor-src/README.md#protocol-v2).

Pentru instalare, compilare, arhitectură și verificări: [ghid aplicație](src/mobile-app/README.md).

**Compatibilitate:** firmware-ul curent folosește **Nano ATmega328P + HC-05, Bluetooth Classic/SPP v2**. Aplicația mobilă a fost construită pentru sketch-ul anterior ArduinoBLE și implementează încă **BLE/GATT v1**. Cele două nu se conectează în starea actuală; aplicația necesită transport SPP, framing v2 și retry pentru comenzile transmise în ferestrele GPS.
