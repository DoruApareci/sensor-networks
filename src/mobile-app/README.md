# GPS Field

Aplicație **.NET MAUI 11 pentru Android și Windows**, compatibilă cu firmware-ul **Nano + HC-05 / SPP v2** din [`../sensor-src`](../sensor-src). Interfață în română, MVVM, setări SQLite și hartă OpenStreetMap. Datele GPS provin de la Arduino.

## Hardware și conexiune

- Arduino Nano ATmega328P; GPS NMEA la 9600 baud, **GPS TX → D2**, D3 nefolosit ca ieșire.
- HC-05 / ZS-040, **TX → D10**, RX ← D11 prin divizor. UART-ul dintre Nano și HC-05 este configurat în firmware la **38400 baud**.
- Aplicația folosește **Bluetooth Classic / RFCOMM**, serviciul Serial Port `00001101-0000-1000-8000-00805f9b34fb`. Nu configurează un baud rate pe telefon și nu cere alegerea unui port COM pe Windows.
- Instrucțiuni complete de cablare și încărcare: [ghid firmware](../sensor-src/README.md).

## Prima conectare

1. Alimentează placa și încarcă firmware-ul v2. Pentru primul fix GPS, pune antena afară, cu cerul liber.
2. În **Dispozitive → Împerechează un senzor**, aplicația deschide setările Bluetooth ale sistemului. Împerechează HC-05; PIN-ul uzual este `1234` sau `0000`. Confirmările sistemului sunt gestionate de utilizator.
3. Revino în aplicație, apasă **Actualizează lista**, apoi alege modulul după nume și adresa MAC. Lista conține dispozitivele împerecheate; unele pot fi căști sau alte echipamente, nu senzori GPS.
4. Aplicația se conectează prin RFCOMM și verifică protocolul v2 înainte de a memora senzorul. Nu conectează automat primul dispozitiv necunoscut din listă.
5. La pornire, revenire și după pierderea conexiunii, conectează direct MAC-ul memorat, fără scanare radio.

Android 12+ solicită permisiunile **Dispozitive din apropiere / BLUETOOTH_CONNECT și BLUETOOTH_SCAN**. Deși aplicația enumeră dispozitive deja împerecheate, biblioteca InTheHand consultă și `BluetoothAdapter.ScanMode`, care cere SCAN. Ambele permisiuni sunt declarate în manifest și cerute la rulare; SCAN folosește `neverForLocation`, fără permisiune de localizare. După actualizarea unui build vechi, acordă permisiunile suplimentare dacă sistemul le solicită. Windows necesită un adaptor Bluetooth Classic și împerecherea HC-05 în sistem. iOS nu este inclus: HC-05 nu oferă SPP/MFi compatibil cu iOS.

**Deconectează** oprește reconectarea până la **Reconectează** sau o nouă selecție. Conexiunea este gestionată în prim-plan: este eliberată la suspendare și reluată la revenire; nu există serviciu Android permanent în fundal. Împerecherea unui alt senzor oprește conexiunea curentă.

## Compilare și rulare

Necesită SDK .NET 11 (selectat de `global.json`), Visual Studio cu uneltele .NET MAUI/Android, Android SDK/JDK compatibile și runtime WebView2 pentru Windows. Ținte: **Android 7 / API 24+**, **Windows 10 build 19041+**.

Din rădăcina repo-ului:

```powershell
dotnet workload restore src/mobile-app/SensorApp/SensorApp.csproj
dotnet restore src/mobile-app/SensorApp.slnx
dotnet build src/mobile-app/SensorApp/SensorApp.csproj -f net11.0-windows10.0.19041.0
dotnet build src/mobile-app/SensorApp/SensorApp.csproj -f net11.0-android
dotnet test src/mobile-app/SensorApp.Tests/SensorApp.Tests.csproj
dotnet run --project src/mobile-app/SensorApp/SensorApp.csproj -f net11.0-windows10.0.19041.0
```

Sau deschide `SensorApp.slnx` în Visual Studio și selectează Windows Machine ori un telefon Android fizic cu USB debugging. Un emulator obișnuit nu înlocuiește un telefon pentru verificarea Bluetooth.

Nu rula `clean` / `Rebuild` din CLI simultan cu build-ul sau depanarea Visual Studio: ambele folosesc același `obj`, inclusiv manifestul Android generat. Dacă apare `MSB6003` cu `obj/.../android/AndroidManifest.xml` lipsă, oprește build-ul/depanarea și rulează **Rebuild** pe Android. Mesajul nu indică lipsa Java când excepția internă numește manifestul. Pentru verificări independente de IDE:

```powershell
dotnet build src/mobile-app/SensorApp/SensorApp.csproj -f net11.0-android --artifacts-path .tmp/verified -m:1
dotnet build src/mobile-app/SensorApp/SensorApp.csproj -f net11.0-windows10.0.19041.0 --artifacts-path .tmp/verified -m:1
dotnet test src/mobile-app/SensorApp.Tests/SensorApp.Tests.csproj --artifacts-path .tmp/verified-tests
```

Build-ul Android Debug produce `SensorApp/bin/Debug/net11.0-android/ro.usv.sensornetworks.gpsfield-Signed.apk`, semnat cu cheia de dezvoltare, potrivit pentru laborator. Windows produce `SensorApp/bin/Debug/net11.0-windows10.0.19041.0/win-x64/SensorApp.exe`; se distribuie cu fișierele din director. Cu `--artifacts-path`, rezultatele sunt în directorul ales.

## Ecrane și setări

| Ecran | Funcții |
|---|---|
| Date GPS | Latitudine, longitudine, oră UTC, dată GPS, sateliți, HDOP, altitudine MSL, viteză, direcție, baterie opțională, stare GPS/Bluetooth și comenzi start/stop/restart |
| Hartă | Poziție actuală / ultima poziție veche, zoom, centrare, copiere coordonate, deschidere în browser |
| Dispozitive | Lista dispozitivelor împerecheate, selecție HC-05, conectare, deconectare, reconectare și deschiderea setărilor sistemului |
| Setări | Reconectare automată, actualizare 200–60000 ms, prag de căutare 0–65535 s; 0 dezactivează pragul |

Harta pornește cu o vedere generală Suceava, **fără marker** până la primul fix. Leaflet JS/CSS sunt incluse local; dalele OpenStreetMap necesită internet. Telemetria și comenzile SPP funcționează offline. Marcajul verde indică date proaspete; marcajul ocru și eticheta „ultima poziție / date vechi” indică date păstrate după pierderea fixului/conexiunii. Un fix nou trebuie să furnizeze și o poziție nouă înainte de a fi afișat ca activ.

Valorile necunoscute sunt afișate ca `—`. HDOP descrie geometria sateliților, nu o eroare în metri. Protocolul nu are indicatori separați pentru validitatea vitezei și direcției; firmware-ul transmite 0 când nu le cunoaște. GPS-ul produce o poziție pe secundă; intervalele mai mici repetă aceeași măsurătoare.

SQLite păstrează MAC-ul, numele, versiunea protocolului și preferințele. Conexiunile BLE vechi sunt eliminate la actualizare, iar restul setărilor sunt păstrate. Parametrii Arduino sunt volatili; aplicația îi reaplică la conectare.

## Protocol v2 și lifecycle

Contract: [`protocol.h`](../sensor-src/protocol.h) și [documentația firmware-ului](../sensor-src/README.md#protocol-v2). Pachetele rămân little-endian, maximum 20 octeți. Fiecare cadru este `[A5][type][length][payload][CRC8]`; CRC-8 folosește polinomul `0x07`, inițializare 0, fără reflexie sau XOR final, peste type + length + payload.

Decodorul acceptă cadre fragmentate sau concatenate, ignoră tipurile necunoscute și se resincronizează după zgomot, lungime invalidă sau CRC greșit. Păstrează cel mult un cadru de 24 octeți între citiri. Pachetele valide cu date în afara contractului sunt respinse.

Nano ascultă GPS-ul și HC-05 pe rând, folosind SoftwareSerial. O comandă trimisă în fereastra GPS poate fi pierdută. Clientul serializează comenzile, corelează răspunsul după **cmd + seq**, așteaptă **600 ms** și retransmite exact aceiași octeți cu **aceeași secvență**, maximum **4 încercări**. La un START/STOP retransmis, `INVALID_STATE` este acceptat drept succes: prima copie poate să fi fost executată. Un răspuns de eroare la prima încercare nu este ignorat.

Conectare: verificare disponibilitate → conectare RFCOMM directă la dispozitivul împerecheat → **GET_STATE** pentru inițierea sesiunii/snapshot-ului → GET_INFO și verificare v2 → citire/aplicare setări → snapshot de stare/poziție. `NO_FIX` este o stare normală de căutare. O conexiune RFCOMM are timeout de 15 secunde; închiderea socket-ului întrerupe operațiile native blocate.

O comandă PING este trimisă după 8 secunde fără alte comenzi, sub limita firmware-ului de 15 secunde fără cadre de la aplicație. Lipsa stării este detectată după cel puțin 5 secunde, cu toleranță pentru intervale de actualizare mai mari. Reconectarea are pauze între 4 și 15 secunde. Permisiunea refuzată, lipsa împerecherii și versiunea incompatibilă opresc încercările până la intervenția utilizatorului.

Stările Bluetooth rămân separate de stările GPS (`BOOTING`, `IDLE`, `GPS_STARTING`, `SEARCHING`, `FIX_ACQUIRED`, `FIX_LOST`, `SEARCH_TIMEOUT`, `ERROR`).

## Structură și verificări

- `SensorApp.Core/Protocol`: pachete v2, framing SPP, CRC și decodor incremental.
- `SensorApp.Core/Services`: transport abstract, comenzi/retry, sesiune/reconectare și SQLite; fără dependență de MAUI.
- `SensorApp/Services/SppSensorTransport.cs`: dispozitive împerecheate, RFCOMM, citire/scriere și închidere pe Android/Windows.
- `SensorApp/ViewModels`, `Views`, `Controls`: MVVM, ecrane native și WebView pentru hartă. Code-behind gestionează doar lifecycle-ul vizual și centrarea hărții.
- `SensorApp.Tests`: contract, CRC, limite, fragmentare, resincronizare, retry/timeout/anulare, corelare, sesiune, keepalive, migrare SQLite și persistență.
- `tools/bt-client/gps_client.py --selftest`: verificare independentă a framing-ului firmware-ului, fără hardware.

Înainte de demonstrație: verifică împerecherea și conectarea pe telefon și Windows, compară telemetria cu monitorul serial, testează pierderea fixului, repornirea plăcii, Bluetooth oprit/refuzul permisiunii, suspendarea/revenirea și funcționarea fără internet. Compilarea și testele automate nu înlocuiesc această verificare cu placa reală.

PDF-ul laboratorului furnizează cerințele minime de afișare. Stack-ul MAUI și receptorul extern urmează cererea utilizatorului. Documentul Word și prezentarea PPT sunt livrabile distincte.

## Biblioteci

- [Microsoft .NET MAUI](https://learn.microsoft.com/dotnet/maui/) 11.0.20; [CommunityToolkit.Mvvm](https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/) 8.4.2 (MIT).
- [InTheHand.Net.Bluetooth](https://github.com/inthehand/32feet/tree/main/InTheHand.Net.Bluetooth) 4.2.5 (MIT), provideri Classic Bluetooth Android și Windows.
- [sqlite-net-pcl](https://github.com/praeclarum/sqlite-net) 1.11.285 (MIT).
- [Leaflet](https://leafletjs.com/) 1.9.4 ([BSD-2-Clause inclus](SensorApp/Resources/Raw/leaflet-LICENSE.txt)).
- [OpenStreetMap](https://www.openstreetmap.org/copyright), [politica dalelor](https://operations.osmfoundation.org/policies/tiles/): utilizare interactivă, fără descărcări în masă sau cache offline propriu.
- Open Sans 1.10: [Apache 2.0](SensorApp/Resources/Raw/OpenSans-LICENSE.txt), [copyright](SensorApp/Resources/Raw/OpenSans-NOTICE.txt).
