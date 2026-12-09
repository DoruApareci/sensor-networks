# host-check

This is a quick syntax and type check of the firmware with the host `g++`. Use it when the Arduino toolchain is not available, for example in cloud agents.

```
tools/host-check/check.sh <path-to-TinyGPSPlus/src>
```

`stubs/` holds minimal fake `Arduino.h` / `SoftwareSerial.h`. The SoftwareSerial signatures were copied from the AVR core 1.8.x. When the firmware uses a new API, add it to the stub with the same signature as the real header.

This check does **not** replace a real board build. On Oleg's PC, build with the IDE's bundled arduino-cli (see the root `CLAUDE.md`).
