# Development tools

The standalone microcontroller sketch is `YARRSMC/YARRSMC.ino`. For now, use Arduino IDE to upload and verify the reader, or Arduino CLI to compile it when the Espressif Arduino core and MFRC522 library are installed.

Example for the ESP32-C6-WROOM-1-N4 development board (4 MB flash; UART USB socket):

```powershell
arduino-cli compile --fqbn "esp32:esp32:esp32c6:CDCOnBoot=default,FlashSize=4M,PartitionScheme=default" YARRSMC
```

For an N8 module, use `FlashSize=8M,PartitionScheme=default_8MB` instead. Future firmware packaging and build scripts can live here, consistent with Drag and YATSS.
