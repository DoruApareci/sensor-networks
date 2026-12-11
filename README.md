# sensor-networks

Proiect pentru disciplina **Rețele de senzori**, Universitatea Ștefan cel Mare din Suceava: receptor GPS pe Arduino și aplicație .NET MAUI pentru Android/Windows.

| Module | Path | Status |
|---|---|---|
| Sensor firmware (Arduino Nano + GPS + HC-05, Bluetooth backend) | [`src/sensor-src`](src/sensor-src) | satellite extension 0.3.0 committed; hardware testing pending |
| GPS Field (.NET MAUI 11, Android + Windows) | [`src/mobile-app`](src/mobile-app) | HC-05 / SPP v2 implemented; end-to-end hardware validation pending |
| PC test client / reference framing code | [`tools/bt-client`](tools/bt-client) | |

The protocol between the two (framing, commands, states, packet formats) is documented in [`src/sensor-src/README.md`](src/sensor-src/README.md#protocol-v2).

Pentru instalare, compilare, arhitectură și verificări: [ghid aplicație](src/mobile-app/README.md).

Firmware-ul și aplicația folosesc **Nano ATmega328P + HC-05, Bluetooth Classic/SPP v2**. Aplicația include framing/CRC, retry cu aceeași secvență în ferestrele GPS și reconectare directă la modulul împerecheat. Alegerea senzorului se face în aplicație după împerecherea în sistem.

Interfața include o diagramă cu pozițiile reale ale sateliților (firmware 0.3.0), hartă cu telefonul și senzorul, conectare în pași și permisiuni în Setări. Localizarea telefonului este opțională și funcționează în prim-plan.
