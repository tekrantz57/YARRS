# Development tools

The standalone microcontroller sketch is `YARRSMC/YARRSMC.ino`. For now, use Arduino IDE to upload and verify the reader, or Arduino CLI to compile it when the Espressif Arduino core and MFRC522 library are installed.

Example for the ESP32-C6-WROOM-1-N4 development board (4 MB flash; UART USB socket):

```powershell
arduino-cli compile --fqbn "esp32:esp32:esp32c6:CDCOnBoot=default,FlashSize=4M,PartitionScheme=default" YARRSMC
```

For an N8 module, use `FlashSize=8M,PartitionScheme=default_8MB` instead. Future firmware packaging and build scripts can live here, consistent with Drag and YATSS.

Run `./tools/Verify.ps1` under PowerShell from the project root to build and test. Add `-Publish` for framework-dependent win-x64 and win-arm64 outputs under `artifacts/verify/packages`. Both require the corresponding .NET 10 Desktop Runtime. Use `-Offline` with an already populated NuGet cache. This limits restore to cached packages and skips the online advisory check for that invocation. CI uses the online default.
