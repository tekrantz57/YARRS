# Reader proof of concept

## Raspberry Pi Pico H quick start

If you already have a matching UF2, wire the reader and start at step 4. The original Pico and Pico H (RP2040) use the same firmware. The H comes with headers fitted. For a solder-free build, choose an RC522 with headers already attached and seven female-to-female jumpers. Wire it with USB unplugged using the table below.

1. In Arduino IDE, add `https://github.com/earlephilhower/arduino-pico/releases/download/global/package_rp2040_index.json` to Additional Boards Manager URLs. Install **Raspberry Pi Pico/RP2040/RP2350** by Earle F. Philhower and the **MFRC522** library by GithubCommunity.
2. Open [YARRSMC.ino](../YARRSMC/YARRSMC.ino). Select **Raspberry Pi Pico** under **Raspberry Pi Pico/RP2040/RP2350** for Pico or Pico H (`rp2040:rp2040:rpipico`). For a Pico 2 W select **Raspberry Pi Pico 2W** instead. The wiring is identical but the firmware images differ.
3. Choose **Sketch > Export Compiled Binary**. Find `YARRSMC.ino.uf2` in the sketch's board-specific build folder.
4. Hold **BOOTSEL** while plugging in a USB data cable, then release it. Copy the UF2 to the new drive (`RPI-RP2` on Pico H). The drive disappears when the Pico restarts. This replaces the firmware on that board.
5. In YARRS, refresh ports, select the new COM port, check **Native USB DTR** and connect. With the console reader use `--port COMx --dtr`. Look for a READY status within a few seconds, then present a fob.

## PiBeam button simulator

An SB Components PiBeam running CircuitPython can stand in for a USB reader during registration tests. Use the [PiBeam simulator](../tools/PiBeam/code.py) on this device. The normal Pico reader UF2 would drive pins shared with the PiBeam's microSD socket and BT3.

1. On the `CIRCUITPY` drive, save any existing `code.py` under another name before copying the simulator there as `code.py`. CircuitPython reloads automatically. No extra libraries are needed.
2. Close any serial monitor. Choose the PiBeam COM port in YARRS and enable **Native USB DTR**. The console equivalent is `dotnet run --project src/Yarrs.Reader -- --port COM11 --dtr` (substitute your port).
3. Check for `INFO STATUS FW=PiBeam-SIM READY` every five seconds. After each connection or reconnection, leave all three buttons released together for at least 30 ms before pressing one. Press BT1, BT2 or BT3 to send `BEEF0001`, `BEEF0002` or `BEEF0003`, respectively. The LED lights while a button is held. Release and press again for another scan.

Use a bench database. YARRS treats these IDs like real fobs, so they can register a racer when automatic sign-in is active. This tests serial input and registration only. To restore the previous program, replace the simulator with the saved original named `code.py`.

## ESP32-C6

Use the Espressif ESP32-C6 development board with ESP32-C6-WROOM-1 module and an MFRC522/RC522 SPI breakout. This is a standalone reader, not a timing controller. The RC522 is a 3.3 V device. Select `ESP32C6 Dev Module` in Arduino IDE, install the `MFRC522` Arduino library (Miguel Balboa / GithubCommunity), and load `YARRSMC/YARRSMC.ino`.

For an Espressif DevKitC-1 with two USB sockets, use the UART socket and disable `USB CDC On Boot`, matching YATSS. Select the CP210x COM port. Set the flash size/partition scheme to match the physical module (N4 = 4 MB/default; N8 = 8 MB/default_8MB). If using the native USB socket instead, enable `USB CDC On Boot` and select the corresponding COM port. Neither UART nor native USB GPIOs are used by this SPI mapping.

The Windows reader defaults to DTR/RTS deasserted to avoid driving the ESP32 USB-to-UART automatic boot/reset circuit. If native USB CDC requires DTR for its connection (for example, Pico USB serial), explicitly pass `--port COMx --dtr`; do not use this option on the ESP32 UART bridge. If the ESP32 is already waiting in ROM download mode, open YARRS with the default settings and briefly press RESET/EN (not BOOT).

## RC522 wiring

Disconnect power first. With the Pico component side up and USB at the top, physical pin 21 is at the bottom right. Count upward on the right edge.

| RC522 label | ESP32-C6 GPIO (primary) | Pico / Pico H / Pico 2 W (physical pin) | Function |
| --- | --- | --- | --- |
| 3.3V | 3V3 | 3V3(OUT) (36) | Power (never 5V) |
| GND | GND | GND (23) | Common ground |
| SDA / SS | GPIO18 | GP17 (22) | SPI chip select (not I2C SDA) |
| SCK | GPIO21 | GP18 (24) | SPI clock |
| MOSI | GPIO19 | GP19 (25) | SPI transmit |
| MISO | GPIO20 | GP16 (21) | SPI receive |
| RST | GPIO22 | GP20 (26) | Reset |
| IRQ | Not connected | Not connected | Not needed |

GPIO numbers are not physical header pin numbers. Confirm the board and module labels before connecting. Use short wires. RC522 reads compatible 13.56 MHz ISO 14443A tags, not arbitrary RFID tags (e.g. 125 kHz fobs). Whether your fob is compatible is a bench test, not an assumption.

## Reader protocol v1

USB serial (115200 baud, 8N1, no flow control). ASCII, one line per message, LF terminator (CRLF also accepted). Firmware 0.2.0-alpha.1 adds an optional ASCII STATUS request terminated by LF. A status line is also emitted roughly every five seconds, for example `INFO STATUS FW=0.2.0-alpha.1 READY` or a line ending in OFFLINE. Existing readers still work. Windows warns after 15 seconds without another status once a heartbeat has been seen. An unsupported banner blocks tags until a compatible banner or new connection.

| Message | Meaning |
| --- | --- |
| `YARRS-RFID 1` | Startup protocol identification |
| `TAG 04A1B2C3` | UID as uppercase, two hexadecimal digits per byte, no delimiters |
| `INFO RC522_READY VERSION=0x92` | Reader initialized successfully; example version value |
| `ERR RC522_NOT_FOUND VERSION=0x00` | Initialization failed; retry automatically after about one second |
| `ERR RC522_LINK_LOST VERSION=0xFF` | Health check failed after initialization; scanning pauses until automatic recovery |

UIDs can contain 4, 7, or 10 bytes; preserve leading zeros and byte order. The host accepts lowercase hex and normalizes to uppercase. Invalid identifiers are rejected; unknown messages are diagnostics, not scan events. The host accepts tags without a startup banner (a USB serial port may open after boot). Firmware halts each selected tag and does not intentionally generate continuous repeats from a held tag. Application-level duplicate registration still must be prevented transactionally in Phase 2. A UID is not a password; cloning is possible.

The firmware checks the version register and initialized configuration about every 250 ms when healthy, and retries initialization about once per second when disconnected. It also checks reader health before emitting a successful scan. A version of `0x00` or `0xFF` usually indicates failed SPI communication; a stable nonzero/non-FF version is not sufficient by itself, so the firmware also checks timer and antenna registers. The additional messages retain the existing `ERR` prefix and are compatible with the Windows parser. Intermittent contacts can still cause missed or repeated reads; soldered connections remain necessary for reliable operation.

## Bench acceptance

1. Open the serial monitor at 115200; reset the reader board and check for the startup banner or a periodic `INFO STATUS` with `READY` after USB reconnects. Close the monitor afterward so YARRS can open the port.
2. Present the fob, check for a complete `TAG` line, remove and re-present it: the UID should be unchanged. Test another card and an incompatible tag if available.
3. Use `--list-ports`, then `--port COMx` (add `--dtr` on Pico boards); verify the same UID displays in YARRS. If no tag is seen, check module power, wiring, compatibility and library first.
4. Verify automatic reader recovery: after an intermittent connection produces `ERR RC522_LINK_LOST`, a restored connection should produce `INFO RC522_READY` without resetting the board, followed by successful tag scans. Power down before changing wiring; avoid shorting pins while powered.
5. Unplug the USB cable and verify host exits/report an error or can be stopped with Ctrl+C. Restart after reconnecting. Simulate a scan without hardware as a separate control experiment.

On 2026-12-29 the ESP32-C6 firmware successfully compiled and uploaded via Arduino IDE, and the user observed three distinct UIDs and repeatable scans on COM16. Unsoldered header contacts were intermittent. With the recovery firmware and the Windows DTR/RTS fix, the user verified normal flash boot, `YARRS-RFID 1`, `INFO RC522_READY VERSION=0x92`, and all three distinct UIDs in the Windows application. End-to-end Phase 1 proof passed; verify sustained reliability after soldering and intentional recovery on a lost connection. On 2026-12-30 the Pico/H build succeeded in Arduino IDE 2.3.11 with Arduino-Pico 6.3.1 and MFRC522 1.4.12. The exported UF2 passed RP2040 family and block sequence checks. Pico/H and Pico 2 W still need physical reader tests. ARM64 remains unverified.
