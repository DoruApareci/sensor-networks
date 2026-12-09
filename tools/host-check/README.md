# host-check

This is a quick syntax and type check of the firmware with the host `g++`. Use it when the Arduino toolchain is not available, for example in cloud agents.

```
tools/host-check/check.sh <path-to-TinyGPSPlus/src>
```

`stubs/` holds minimal fake `Arduino.h` / `ArduinoBLE.h`. Their signatures were copied from ArduinoBLE 2.1.1 (`BLECharacteristic.h`, `BLELocalDevice.h`, `BLEStringCharacteristic.h`, `BLETypedCharacteristics.h`). When the firmware uses a new API, add it to the stub with the same signature as the real header.

This check does **not** replace a real board build in the Arduino IDE.
