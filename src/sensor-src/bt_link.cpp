#include "bt_link.h"
#include "config.h"

using namespace proto;

// ------------------------------------------------------------- lifecycle ---
void BtLink::begin(SoftwareSerial& bt, SoftwareSerial& gps, CommandHandler handler) {
  bt_ = &bt;
  gps_ = &gps;
  handler_ = handler;
#if BT_STATE_PIN >= 0
  pinMode(BT_STATE_PIN, INPUT);
#endif
  listenGps(millis(), 0);
}

bool BtLink::takeSyncRequest() {
  if (!syncRequested_) return false;
  syncRequested_ = false;
  return true;
}

// ------------------------------------------------- reception time-sharing ---
void BtLink::listenGps(uint32_t now, uint32_t gpsBytes) {
  gps_->listen();             // also drops anything half-received
  if (mode_ == Mode::APP) appMs_ += now - appOpenedMs_;
  mode_ = Mode::GPS;
  listenStartMs_ = now;
  gpsBytesAtListen_ = gpsBytes;
  burstStartMs_ = 0;
}

void BtLink::openAppWindow(uint32_t now, uint32_t until) {
  bt_->listen();
  mode_ = Mode::APP;
  appOpenedMs_ = now;
  appUntilMs_ = until;
  lastAppByteMs_ = now - LINK_APP_BYTE_HOLD_MS;
  rx_ = Rx::SOF;              // a frame cut by the GPS window is lost anyway
}

void BtLink::update(bool gpsRunning, uint32_t gpsBytes, uint32_t gpsLastByteMs) {
  const uint32_t now = millis();

  // ---- connection tracking (HC-05 accepts connections by itself)
#if BT_STATE_PIN >= 0
  const bool pinConnected = digitalRead(BT_STATE_PIN) == HIGH;
  if (pinConnected && !connected_) syncRequested_ = true;
  connected_ = pinConnected;
#else
  if (connected_ && now - lastFrameMs_ > BT_LINK_IDLE_MS) connected_ = false;
#endif

  if (mode_ == Mode::GPS) {
    if (!gpsRunning) {                       // GPS off: the phone gets the receiver
      openAppWindow(now, now);
      return;
    }
    const bool got = gpsBytes != gpsBytesAtListen_;
    if (got && burstStartMs_ == 0) burstStartMs_ = gpsLastByteMs;

    if (got && now - gpsLastByteMs >= LINK_GPS_GAP_MS) {
      // Burst over: the phone gets the gap until just before the next burst.
      uint32_t until = burstStartMs_ + LINK_GPS_PERIOD_MS - LINK_GPS_GUARD_MS;
      if ((int32_t)(until - (now + LINK_APP_MIN_MS)) < 0) until = now + LINK_APP_MIN_MS;
      openAppWindow(now, until);
    } else if (now - listenStartMs_ >= LINK_GPS_MAX_MS) {
      // GPS silent (or never pausing): still give the phone a turn.
      openAppWindow(now, now + (got ? LINK_APP_MIN_MS : LINK_APP_IDLE_MS));
    }
    return;
  }

  // ---- APP window
  while (bt_->available() > 0) {
    lastAppByteMs_ = millis();
    feed((uint8_t)bt_->read(), lastAppByteMs_);
  }
  if (!gpsRunning) return;
  const int32_t over = (int32_t)(now - appUntilMs_);
  const bool frameArriving = rx_ != Rx::SOF && now - lastAppByteMs_ < LINK_APP_BYTE_HOLD_MS;
  if (over >= 0 && (!frameArriving || over > 200)) {
    listenGps(now, gpsBytes);
  }
}

// --------------------------------------------------------------- framing ---
uint8_t BtLink::crc8(uint8_t crc, uint8_t b) {
  crc ^= b;
  for (uint8_t i = 0; i < 8; i++) crc = (crc & 0x80) ? (uint8_t)((crc << 1) ^ 0x07) : (uint8_t)(crc << 1);
  return crc;
}

void BtLink::feed(uint8_t b, uint32_t now) {
  switch (rx_) {
    case Rx::SOF:
      if (b == FRAME_SOF) rx_ = Rx::TYPE;
      break;
    case Rx::TYPE:
      rxType_ = b;
      rxCrc_ = crc8(0, b);
      rx_ = Rx::LEN;
      break;
    case Rx::LEN:
      if (b > MAX_PACKET) { rx_ = (b == FRAME_SOF) ? Rx::TYPE : Rx::SOF; break; }  // resync
      rxLen_ = b;
      rxPos_ = 0;
      rxCrc_ = crc8(rxCrc_, b);
      rx_ = rxLen_ ? Rx::PAYLOAD : Rx::CRC;
      break;
    case Rx::PAYLOAD:
      rxBuf_[rxPos_++] = b;
      rxCrc_ = crc8(rxCrc_, b);
      if (rxPos_ >= rxLen_) rx_ = Rx::CRC;
      break;
    case Rx::CRC:
      rx_ = Rx::SOF;
      if (b == rxCrc_) {
        onFrame(rxType_, rxBuf_, rxLen_, now);
      } else {
#if DEBUG_LOG
        Serial.println(F("[bt] bad crc, frame dropped"));
#endif
      }
      break;
  }
}

void BtLink::onFrame(uint8_t type, const uint8_t* data, uint8_t len, uint32_t now) {
  if (type != (uint8_t)FrameType::COMMAND) return;  // the app only sends commands
  lastFrameMs_ = now;
#if BT_STATE_PIN < 0
  if (!connected_) {
    connected_ = true;
    syncRequested_ = true;
#if DEBUG_LOG
    Serial.println(F("[bt] app connected"));
#endif
  }
#endif
  if (len < CMD_HEADER) {
    respond((Command)0, 0, Status::INVALID_LENGTH);  // can't read cmd/seq
    return;
  }
  if (handler_) handler_((Command)data[0], data[1], data + CMD_HEADER, (uint8_t)(len - CMD_HEADER));
}

void BtLink::sendFrame(FrameType type, const void* payload, uint8_t len) {
  if (len > MAX_PACKET) len = MAX_PACKET;
  uint8_t buf[MAX_PACKET + FRAME_OVERHEAD];
  buf[0] = FRAME_SOF;
  buf[1] = (uint8_t)type;
  buf[2] = len;
  if (payload && len) memcpy(buf + 3, payload, len);
  uint8_t crc = 0;
  for (uint8_t i = 1; i < 3 + len; i++) crc = crc8(crc, buf[i]);
  buf[3 + len] = crc;
  bt_->write(buf, len + FRAME_OVERHEAD);
}

// ------------------------------------------------------------ publishing ---
void BtLink::sendState(const StatePacket& s) { sendFrame(FrameType::STATE, &s, sizeof(s)); }

void BtLink::sendPosition(const PositionPacket& p) { sendFrame(FrameType::POSITION, &p, sizeof(p)); }

void BtLink::sendSatellites(const SatelliteChunkHeader& header, const SatelliteEntry* entries, uint8_t count) {
  uint8_t payload[MAX_PACKET];
  if (count > SKY_SATS_PER_CHUNK) return;
  memcpy(payload, &header, sizeof(header));
  if (count) memcpy(payload + sizeof(header), entries, count * sizeof(SatelliteEntry));
  sendFrame(FrameType::SATELLITES, payload, sizeof(header) + count * sizeof(SatelliteEntry));
}

void BtLink::respond(Command cmd, uint8_t seq, Status status, const void* payload, uint8_t len) {
  uint8_t buf[MAX_PACKET];
  if (len > MAX_PACKET - RESP_HEADER) len = MAX_PACKET - RESP_HEADER;
  buf[0] = (uint8_t)cmd;
  buf[1] = seq;
  buf[2] = (uint8_t)status;
  if (payload && len) memcpy(buf + RESP_HEADER, payload, len);
  sendFrame(FrameType::RESPONSE, buf, RESP_HEADER + len);
}
