# GPS Field

Aplicație **.NET MAUI 11**, Android și Windows, pentru protocolul BLE v1 al sketch-ului anterior (istoric: commit `3e3f040`). Interfață în română, MVVM, setări SQLite și hartă OpenStreetMap. Nu folosește GPS-ul telefonului și nu generează coordonate demonstrative.

**Compatibilitate curentă:** firmware-ul din [`../sensor-src`](../sensor-src) a fost migrat separat la **Nano clasic + HC-05, SPP v2**. Clientul mobil implementează încă **BLE/GATT v1** și nu se poate conecta la acest firmware. Transportul SPP pentru Android/Windows, framing-ul v2 și retry-ul comenzilor în ferestrele GPS rămân de implementat. Build-urile și testele descrise mai jos validează implementarea BLE existentă.

## Hardware de referință

La implementarea inițială, utilizatorul a indicat drept referință **codul Arduino existent atunci**: Nano 33 BLE / Nano 33 IoT sau altă placă acceptată de ArduinoBLE, GPS NMEA (NEO-6M) pe `Serial1`, 9600 baud. Acesta este hardware-ul acceptat de clientul mobil actual. Hardware-ul confirmat ulterior și cablarea HC-05 sunt documentate în [`../sensor-src/README.md`](../sensor-src/README.md).

HC-05 este Bluetooth Classic/SPP, nu BLE. Sketch-ul curent îl acceptă, dar clientul GATT din aplicație necesită migrare. Nu modifica firmware-ul sau cablarea confirmată doar pentru a potrivi clientul BLE anterior.

## Pornire

Necesită SDK .NET 11 (selectat de `global.json` din rădăcina repo-ului), Visual Studio cu uneltele .NET MAUI/Android, Android SDK/JDK compatibile SDK-ului și runtime WebView2 pentru Windows.

Ținte: **Android 7 / API 24+**, **Windows 10 build 19041+**, adaptor Bluetooth Low Energy. Nu sunt incluse iOS sau macOS.

Comenzile următoare se execută din rădăcina repo-ului:

```powershell
dotnet workload restore src/mobile-app/SensorApp/SensorApp.csproj
dotnet restore src/mobile-app/SensorApp.slnx
dotnet build src/mobile-app/SensorApp/SensorApp.csproj -f net11.0-windows10.0.19041.0
dotnet build src/mobile-app/SensorApp/SensorApp.csproj -f net11.0-android
dotnet test src/mobile-app/SensorApp.Tests/SensorApp.Tests.csproj
```

Pentru rulare Windows:

```powershell
dotnet run --project src/mobile-app/SensorApp/SensorApp.csproj -f net11.0-windows10.0.19041.0
```

Sau deschide `SensorApp.slnx` în Visual Studio și selectează `SensorApp`, apoi Windows Machine sau un telefon Android fizic cu USB debugging. Un emulator obișnuit nu înlocuiește un telefon pentru verificarea BLE.

Nu rula `clean` / `Rebuild` din CLI simultan cu build-ul sau depanarea din Visual Studio: ambele folosesc același `obj`, inclusiv copia generată a `AndroidManifest.xml`. Dacă apare `MSB6003` cu acel fișier lipsă, oprește build-ul/depanarea și rulează **Rebuild** pe Android. Mesajul nu indică lipsa `java.exe` când excepția internă numește manifestul. Pentru verificări CLI în paralel cu IDE-ul, folosește un director separat:

```powershell
dotnet build src/mobile-app/SensorApp/SensorApp.csproj -f net11.0-android --artifacts-path .tmp/verified -m:1
```

Build-ul Android Debug produce `SensorApp/bin/Debug/net11.0-android/ro.usv.sensornetworks.gpsfield-Signed.apk`, semnat cu cheia de dezvoltare. Este potrivit pentru laborator, nu pentru publicare în magazin. Executabilul Windows este `SensorApp/bin/Debug/net11.0-windows10.0.19041.0/win-x64/SensorApp.exe`; se distribuie împreună cu fișierele din director, nu singur.

## Prima conectare

1. Încarcă sketch-ul și alimentează placa. Pentru primul fix GPS, pune antena afară, cu cerul liber.
2. Deschide **Dispozitive → Caută senzori GPS**. Acordă permisiunea Bluetooth / Dispozitive din apropiere. Căutarea durează 8 secunde și poate fi anulată.
3. Pe Android 7–11, scanarea BLE necesită permisiunea și serviciul Locație active. Acestea sunt cerințe Android pentru scanare; coordonatele afișate vin în continuare de la Arduino. Android 12+ solicită doar accesul Bluetooth necesar.
4. Alege senzorul din listă. Sunt acceptate numai reclame cu UUID-ul serviciului GPS, nu orice dispozitiv Bluetooth cu un nume asemănător.
5. După descoperire, abonare la notificări și verificarea protocolului, aplicația memorează ID-ul și numele în SQLite. La pornire, revenire în aplicație și după pierderea conexiunii, caută exact acest ID.

BLE/GATT nu necesită obligatoriu împerechere în setările sistemului; firmware-ul actual nu impune bonding. Dacă sistemul cere confirmare, utilizatorul o gestionează. Selecția inițială rămâne în aplicație. Nu se conectează automat la primul senzor necunoscut.

**Deconectează** oprește reconectarea până la **Reconectează** sau o nouă selecție. Pentru schimbarea senzorului în timpul conectării, oprește întâi conexiunea, apoi scanează din nou. Conexiunea este gestionată în prim-plan: aplicația o eliberează când este suspendată și o reia la revenire; nu există serviciu Android permanent în fundal.

## Ecrane

| Ecran | Funcții |
|---|---|
| Date GPS | Latitudine, longitudine, oră UTC, dată GPS, sateliți, HDOP, altitudine MSL, viteză, direcție, baterie opțională, stare GPS și Bluetooth |
| Hartă în Date GPS | Poziție actuală / ultima poziție veche, zoom, centrare, copiere coordonate, deschidere în browser |
| Dispozitive | Scanare filtrată pe serviciu, selecție, conectare, deconectare, reconectare, acces la setările de permisiuni |
| Setări | Reconectare automată, interval 200–60000 ms, prag de căutare 0–65535 s; 0 dezactivează pragul |

Harta pornește cu o vedere generală Suceava, **fără marker** până la primul fix. Leaflet JS/CSS sunt incluse în aplicație. Dalele OpenStreetMap necesită internet; datele GPS și comenzile BLE funcționează offline. Marcajul verde indică date proaspete; marcajul ocru și eticheta „ultima poziție / date vechi” indică date păstrate după pierderea fixului/conexiunii. Harta poate fi deplasată liber; **Centrează** revine la senzor.

Valorile necunoscute sunt afișate ca `—`. HDOP descrie geometria sateliților, nu o precizie măsurată în metri. Protocolul v1 nu are indicatori separați de validitate pentru viteză și direcție; firmware-ul transmite 0 când aceste valori nu sunt disponibile.

## Structură

```text
SensorApp.slnx
SensorApp.Core/
  Protocol/             UUID-uri, comenzi, decodare little-endian, validare
  Services/
    ISensorTransport    Interfața transportului GATT, independentă de MAUI
    SensorClient        Comenzi serializate, cmd + seq, timeout și notificări
    SensorSession       Conectare, sincronizare, reconectare, prospețime, lifecycle
    SettingsStore       Setări și ultimul dispozitiv în SQLite
SensorApp/
  Services/             Transport InTheHand.BluetoothLE pentru Android/Windows
  ViewModels/           CommunityToolkit.Mvvm; comenzi și datele ecranelor
  Views/                Dashboard, Dispozitive, Setări, bindings tipizate
  Controls/             WebView pentru hartă; fără logică BLE în views
  Platforms/            Permisiuni și manifestele platformelor
  Resources/Raw/        Hartă, Leaflet și licență
SensorApp.Tests/        Teste de protocol, lifecycle/reconectare și SQLite real
```

Serviciile și ViewModel-ul sunt injectate în `MauiProgram`. `SensorApp.Core` nu depinde de MAUI și poate fi testat fără telefon, Bluetooth sau workload-uri mobile. Code-behind gestionează doar lifecycle-ul vizual și centrarea hărții.

## Contract și stări

Contractul implementat de client este **BLE v1**, descris în această secțiune și în `SensorApp.Core/Protocol/GpsProtocol.cs`. [`../sensor-src/protocol.h`](../sensor-src/protocol.h) și [documentația firmware-ului](../sensor-src/README.md#protocol-v2) definesc acum **SPP v2**, care încă nu este implementat în aplicație. Clientul BLE folosește pachete de maximum 20 octeți, little-endian, fără schimbarea MTU. Răspunsurile sunt corelate după **comandă și secvență**; o singură comandă este în curs, cu timeout de 2 secunde. Comenzile de control nu sunt reluate automat după timeout.

Conectare: verificare disponibilitate → scanare după UUID și ID ales → GATT → abonare Response, State, Position → GET_INFO și verificare versiune → GET_SETTINGS → aplicare preferințe → GET_STATE → GET_POSITION. `NO_FIX` la ultima comandă este o stare normală de căutare, nu o eroare de conectare.

Reconectarea are pauze între 4 și 15 secunde și poate fi anulată. Lipsa heartbeat-ului este detectată în funcție de intervalul configurat. Deconectarea și datele invalide invalidează imediat indicatorul „fix activ”. Versiunea incompatibilă și permisiunea refuzată opresc încercările până la intervenția utilizatorului. Valorile enum necunoscute sunt păstrate și afișate explicit; pachetele trunchiate sau coordonatele în afara limitelor sunt respinse.

Stările locale Bluetooth sunt separate de stările GPS (`BOOTING`, `IDLE`, `GPS_STARTING`, `SEARCHING`, `FIX_ACQUIRED`, `FIX_LOST`, `SEARCH_TIMEOUT`, `ERROR`). Setările de pe Arduino sunt volatile; aplicația salvează preferințele în SQLite și le reaplică la conectare.

## Validare

Teste automate: decodare coordonate cu semn, unități și UTC; sentinel-uri; limite de pachet; versiune incompatibilă; limite comenzi; răspunsuri cu comandă/secvență greșite; timeout/anulare; cereri concurente; pierderea conexiunii; selecția exactă a ID-ului memorat; reaplicarea setărilor; pierderea fixului; reconectare și suspendare; persistență SQLite după redeschidere.

Pașii de mai jos se aplică unui senzor BLE v1. Pentru placa HC-05 confirmată, implementează întâi transportul SPP v2; aceste verificări nu pot valida încă legătura cu firmware-ul curent.

Validare pe echipament necesară înainte de demonstrație:

1. Confirmă placa și pinout-ul, compilează/încarcă sketch-ul în Arduino IDE.
2. Verifică scanare + conectare pe un telefon Android și pe Windows cu adaptor BLE.
3. Afară: compară coordonate, dată/oră UTC și sateliți cu monitorul serial.
4. Acoperă antena / mută receptorul în interior: verifică avertismentul și poziția marcată veche.
5. Scoate alimentarea plăcii, apoi reconecteaz-o: verifică reconectarea și reaplicarea setărilor.
6. Oprește Bluetooth, refuză permisiunea, apoi restabilește-le: verifică mesajele și reluarea manuală.
7. Închide/redeschide aplicația: verifică senzorul și setările memorate. Fără internet: telemetria trebuie să continue și harta să explice lipsa dalelor.

PDF-ul laboratorului a fost folosit drept context pentru informațiile minime afișate. Stack-ul MAUI și receptorul extern urmează cererea utilizatorului. Documentul Word și prezentarea PPT din PDF sunt livrabile distincte, în afara inițializării și implementării aplicației.

## Biblioteci și referințe

- [Microsoft .NET MAUI](https://learn.microsoft.com/dotnet/maui/) și [WebView](https://learn.microsoft.com/dotnet/maui/user-interface/controls/webview)
- [CommunityToolkit.Mvvm](https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/) 8.4.2 (MIT)
- [InTheHand.BluetoothLE](https://github.com/inthehand/32feet/tree/main/InTheHand.BluetoothLE) 4.0.45 (MIT), cu provideri Android și Windows
- [sqlite-net-pcl](https://github.com/praeclarum/sqlite-net) 1.11.285 (MIT)
- [Leaflet](https://leafletjs.com/) 1.9.4 (BSD-2-Clause); [licența inclusă](SensorApp/Resources/Raw/leaflet-LICENSE.txt)
- [OpenStreetMap](https://www.openstreetmap.org/copyright), [politica dalelor publice](https://operations.osmfoundation.org/policies/tiles/): utilizare interactivă, fără descărcări în masă sau cache offline propriu

Fonturile Open Sans 1.10 din șablonul MAUI sunt distribuite sub [Apache 2.0](SensorApp/Resources/Raw/OpenSans-LICENSE.txt); [notificare copyright](SensorApp/Resources/Raw/OpenSans-NOTICE.txt).
