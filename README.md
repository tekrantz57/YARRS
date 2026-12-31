# YARRS — Yet Another Racing Registration System

An offline companion to Drag and YATSS for slot-car racer registration, RFID identification and historical racing statistics. Neither timing application depends on YARRS.

## Race desk and historical results (0.2.0-alpha.1)

Run the Windows registration application (Phase 2):

```powershell
dotnet run --project src/Yarrs.Win
```

The desk starts in self-service. On first use, set the shared Race Director PIN before leaving the station unattended. See the [race desk guide](docs/REGISTRATION.md) for setup and withdrawals.

It stores racer records, RFID assignments, event registrations and reviewed results in SQLite. Opening a version 1 through 6 database creates a backup and upgrades it to version 7. See [credentials and future readers](docs/CREDENTIALS.md). To experiment without using the normal database, choose a separate file:

```powershell
dotnet run --project src/Yarrs.Win -- --db .\artifacts\bench.sqlite
```

See [registration workflow](docs/REGISTRATION.md) for the next bench test and backup/restore instructions.

## RFID proof of concept (Phase 1)

The initial Windows console application displays RFID UIDs from a simulated reader or a USB serial reader. It deliberately does not register racers or persist scans. It remains available as a standalone bench diagnostic.

Prerequisites: .NET 10 SDK (or newer SDK capable of targeting .NET 10), and for real hardware, an RC522 and a Raspberry Pi Pico / Pico H, Pico 2 W or ESP32-C6. See the [Pico H quick start and wiring guide](docs/RFID.md) for board selection, firmware and USB settings.

```powershell
dotnet run --project src/Yarrs.Reader -- --simulate
dotnet run --project src/Yarrs.Reader -- --list-ports
dotnet run --project src/Yarrs.Reader -- --port COM5
dotnet run --project tests/Yarrs.Tests
```

`YARRS.slnx` opens the initial projects together. On 2026-12-29 the reader built with zero warnings/errors, all 26 protocol/framing checks passed, and simulated input worked. Real tag scans worked via Arduino IDE on ESP32-C6; the Windows serial port initially asserted DTR and the device entered ROM download mode. After deasserting DTR/RTS, the user verified three distinct RFID credentials through the YARRS Windows console on COM16, with an RC522 version register of `0x92`. End-to-end RFID proof of concept passed. Sustained reader reliability with soldered headers, live automatic reconnection, Pico/H, Pico 2 W and ARM64 verification remain outstanding.

In simulation mode, enter a UID such as `04a1b2c3`, or paste a `TAG 04A1B2C3` protocol line. Enter `quit` to exit. Use Ctrl+C to exit serial mode. These example UIDs are fictional.

* [Hardware and reader protocol](docs/RFID.md)
* [Microcontroller firmware](YARRSMC/YARRSMC.ino)
* [Export review and integration proposal](docs/INTEGRATION.md)
* [Architecture and roadmap](docs/ROADMAP.md)

The microcontroller sketch lives in `YARRSMC/`, following the conventions of Drag and YATSS. The Windows application, reader, data storage, and shared logic remain independent projects under `src/`; automated tests are under `tests/`.

No changes to Drag or YATSS are required for Phase 1 or manual historical import. See [MIT license](LICENSE).
