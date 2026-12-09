#pragma once
#include <Arduino.h>
enum { BLERead=2, BLEWriteWithoutResponse=4, BLEWrite=8, BLENotify=16 };
enum BLEDeviceEvent { BLEConnected, BLEDisconnected };
enum { BLESubscribed, BLEUnsubscribed, BLEWritten };
class BLEDevice { public: String address(){return String();} };
class BLECharacteristic;
typedef void (*BLECharacteristicEventHandler)(BLEDevice, BLECharacteristic);
typedef void (*BLEDeviceEventHandler)(BLEDevice);
class BLECharacteristic { public:
 BLECharacteristic(){}
 BLECharacteristic(const char*, uint16_t, int, bool=false){}
 const uint8_t* value() const; int valueLength() const;
 int writeValue(const uint8_t value[], int length, bool withResponse = true);
 int writeValue(const void* value, int length, bool withResponse = true);
 int writeValue(const char* value, bool withResponse = true);
 int writeValue(uint8_t value, bool withResponse = true);
 int writeValue(uint16_t value, bool withResponse = true);
 void setEventHandler(int, BLECharacteristicEventHandler); };
class BLEStringCharacteristic : public BLECharacteristic { public:
 BLEStringCharacteristic(const char*, unsigned int, int){} int writeValue(const String&); String value(); };
template<class T> class BLETypedCharacteristic : public BLECharacteristic { public:
 BLETypedCharacteristic(const char*, unsigned int){} int writeValue(T); T value(); };
class BLEUnsignedCharCharacteristic : public BLETypedCharacteristic<unsigned char> { public:
 BLEUnsignedCharCharacteristic(const char*u, unsigned int p):BLETypedCharacteristic(u,p){} };
class BLEService { public: BLEService(const char*){} void addCharacteristic(BLECharacteristic&); };
class BLELocalDevice { public: int begin(); String address() const; bool setAdvertisedService(const BLEService&);
 bool setLocalName(const char*); void setDeviceName(const char*); int advertise(); void poll(); void addService(BLEService&);
 void setEventHandler(BLEDeviceEvent, BLEDeviceEventHandler); };
extern BLELocalDevice BLE;
