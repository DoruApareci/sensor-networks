#pragma once
#include <stdint.h>
#include <string.h>
#include <stdlib.h>
#include <stdio.h>
#include <math.h>
#include <ctype.h>
#include <string>
typedef uint8_t byte;
#define HIGH 1
#define LOW 0
#define OUTPUT 1
#define INPUT 0
#define LED_BUILTIN 13
#define A0 14
#define HEX 16
#define F(x) x
#define PI 3.14159265358979
#define TWO_PI (2*PI)
#define radians(d) ((d)*PI/180.0)
#define degrees(r) ((r)*180.0/PI)
#define sq(x) ((x)*(x))
unsigned long millis();
void pinMode(int,int); void digitalWrite(int,int); int digitalRead(int); int analogRead(int); void analogReadResolution(int);
class String { std::string s; public: String(const char*c=""):s(c){} String(const std::string&x):s(x){}
 void replace(const char*a,const char*b){} void toUpperCase(){} unsigned length()const{return s.size();}
 String substring(unsigned i)const{return String(s.substr(i));} const char*c_str()const{return s.c_str();}};
class Print { public: template<class T> void print(T){} template<class T> void print(T,int){} template<class T> void println(T){} void println(){}
 size_t write(uint8_t){return 1;} size_t write(const uint8_t*,size_t n){return n;} };
class Stream : public Print { public: virtual int available(){return 0;} virtual int read(){return -1;} };
class HardwareSerial : public Stream { public: void begin(unsigned long){} void end(){} };
extern HardwareSerial Serial;
