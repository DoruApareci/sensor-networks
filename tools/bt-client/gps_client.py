#!/usr/bin/env python3
"""Minimal PC client for the sensor protocol v2 (HC-05 / Classic Bluetooth SPP).

Stdlib only. Pair the HC-05 with the PC first (Windows Settings > Bluetooth,
PIN 1234 or 0000). Windows then creates an "Outgoing" Standard Serial over
Bluetooth COM port; pass that port here.

  python tools/bt-client/gps_client.py COM7            # GET_INFO, GET_STATE, then listen
  python tools/bt-client/gps_client.py COM7 --seconds 60
  python tools/bt-client/gps_client.py --selftest      # framing round-trip, no hardware

Also a reference implementation of the framing for the mobile app.
"""
import argparse
import os
import struct
import sys
import threading
import time

SOF = 0xA5
MAX_PACKET = 20
T_COMMAND, T_RESPONSE, T_STATE, T_POSITION = 0x01, 0x02, 0x03, 0x04

CMD = {"PING": 0x01, "GET_INFO": 0x02, "GET_STATE": 0x03, "GET_POSITION": 0x04,
       "GPS_START": 0x10, "GPS_STOP": 0x11, "GPS_RESTART": 0x12,
       "SET_UPDATE_INTERVAL": 0x20, "SET_SEARCH_TIMEOUT": 0x21, "GET_SETTINGS": 0x22}
CMD_NAME = {v: k for k, v in CMD.items()}
STATUS = ["OK", "UNKNOWN_COMMAND", "INVALID_LENGTH", "INVALID_VALUE", "INVALID_STATE", "NO_FIX"]
STATE = ["BOOTING", "IDLE", "GPS_STARTING", "SEARCHING", "FIX_ACQUIRED", "FIX_LOST",
         "SEARCH_TIMEOUT", "ERROR"]
ERROR = ["NONE", "GPS_NOT_RESPONDING", "GPS_BAD_DATA", "FIX_TIMEOUT", "BLE_INIT_FAILED"]


def crc8(data: bytes) -> int:
    crc = 0
    for b in data:
        crc ^= b
        for _ in range(8):
            crc = ((crc << 1) ^ 0x07) & 0xFF if crc & 0x80 else (crc << 1) & 0xFF
    return crc


def encode(ftype: int, payload: bytes) -> bytes:
    assert len(payload) <= MAX_PACKET
    body = bytes([ftype, len(payload)]) + payload
    return bytes([SOF]) + body + bytes([crc8(body)])


class Decoder:
    """Byte-at-a-time frame parser; resyncs on bad length or CRC."""

    def __init__(self):
        self.buf = bytearray()

    def feed(self, data: bytes):
        self.buf += data
        frames = []
        while True:
            i = self.buf.find(SOF)
            if i < 0:
                self.buf.clear()
                return frames
            del self.buf[:i]
            if len(self.buf) < 3:
                return frames
            ftype, n = self.buf[1], self.buf[2]
            if n > MAX_PACKET:
                del self.buf[0]
                continue
            if len(self.buf) < n + 4:
                return frames
            body = bytes(self.buf[1:3 + n])
            if crc8(body) == self.buf[3 + n]:
                frames.append((ftype, body[2:]))
                del self.buf[:n + 4]
            else:
                del self.buf[0]


def describe(ftype: int, p: bytes) -> str:
    if ftype == T_STATE and len(p) >= 16:
        st, err, flags, sats, hdop, bat, _, search, fixage, up = struct.unpack("<BBBBHBBHHI", p[:16])
        return (f"STATE {STATE[st] if st < len(STATE) else st} err={ERROR[err] if err < len(ERROR) else err} "
                f"flags=0x{flags:02X} sats={sats} hdop={'?' if hdop == 0xFFFF else hdop / 100} "
                f"search={search}s fixAge={'never' if fixage == 0xFFFF else fixage} up={up}s")
    if ftype == T_POSITION and len(p) >= 20:
        lat, lon, alt, spd, crs, ts = struct.unpack("<iiiHHI", p[:20])
        return (f"POSITION {lat / 1e7:.7f},{lon / 1e7:.7f} alt={alt / 100:.1f}m "
                f"speed={spd / 100:.2f}m/s course={crs / 100:.1f} t={ts}")
    if ftype == T_RESPONSE and len(p) >= 3:
        cmd, seq, status = p[0], p[1], p[2]
        rest = p[3:]
        extra = ""
        if cmd == CMD["GET_INFO"] and len(rest) >= 8:
            pv, a, b, c, board, caps, _ = struct.unpack("<BBBBBHB", rest[:8])
            extra = f" proto=v{pv} fw={a}.{b}.{c} board={board} caps=0x{caps:X}"
        elif cmd == CMD["GET_SETTINGS"] and len(rest) >= 5:
            iv, to, auto = struct.unpack("<HHB", rest[:5])
            extra = f" interval={iv}ms searchTimeout={to}s autoStart={auto}"
        elif rest and cmd != CMD["GET_STATE"]:
            extra = " " + rest.hex()
        return (f"RESPONSE {CMD_NAME.get(cmd, hex(cmd))} seq={seq} "
                f"{STATUS[status] if status < len(STATUS) else status}{extra}")
    return f"frame type=0x{ftype:02X} {p.hex()}"


def selftest() -> int:
    d = Decoder()
    state = struct.pack("<BBBBHBBHHI", 3, 0, 3, 5, 120, 0xFF, 0, 12, 0xFFFF, 99)
    stream = (b"\x00garbage\xA5\x99" + encode(T_STATE, state) + encode(T_RESPONSE, b"\x01\x07\x00hi")
              + encode(T_COMMAND, b"\x02\x01")[:-1] + b"\x00" + encode(T_POSITION, bytes(20)))
    got = []
    for b in stream:                      # one byte at a time, like a radio
        got += d.feed(bytes([b]))
    types = [t for t, _ in got]
    assert types == [T_STATE, T_RESPONSE, T_POSITION], types
    assert encode(T_COMMAND, b"\x02\x07") == bytes([0xA5, 0x01, 0x02, 0x02, 0x07, crc8(b"\x01\x02\x02\x07")])
    for t, p in got:
        print(describe(t, p))
    print("selftest OK, GET_INFO seq 7 frame =", encode(T_COMMAND, b"\x02\x07").hex(" "))
    return 0


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("port", nargs="?", help="Bluetooth SPP COM port, e.g. COM7")
    ap.add_argument("--seconds", type=float, default=30)
    ap.add_argument("--selftest", action="store_true")
    a = ap.parse_args()
    if a.selftest:
        return selftest()
    if not a.port:
        ap.error("port required")
    path = a.port if a.port.startswith("\\\\") or os.name != "nt" else "\\\\.\\" + a.port
    f = open(path, "r+b", buffering=0)    # BT virtual COM: baud rate does not matter
    dec = Decoder()
    stop = time.time() + a.seconds

    def reader():
        while time.time() < stop:
            data = f.read(1)
            if data:
                for t, p in dec.feed(data):
                    print(time.strftime("%H:%M:%S"), describe(t, p), flush=True)

    threading.Thread(target=reader, daemon=True).start()
    seq = 0
    # The sensor only hears the phone between GPS bursts: retry until answered.
    for name in ("GET_INFO", "GET_SETTINGS", "GET_STATE"):
        for _ in range(3):
            seq = (seq + 1) & 0xFF
            f.write(encode(T_COMMAND, bytes([CMD[name], seq])))
            time.sleep(0.6)
    while time.time() < stop:
        time.sleep(0.2)
    return 0


if __name__ == "__main__":
    sys.exit(main())
