# Architecture and roadmap

## Deployment status

YARRS, Drag and YATSS are in development. There are no existing installations to migrate. Keep bench data safe and support historical race exports. Ownership transfers are deferred.

## Technology proposal

Use C#/.NET 10 and Windows Forms to align with Drag and YATSS (both currently target .NET 10 Windows, use Microsoft.Data.Sqlite and System.IO.Ports, and separate hardware-facing functionality from application logic). .NET 10 is supported here by the installed SDK/runtime and is the conservative LTS target. Keep the domain/import layer platform-neutral, and isolate serial I/O. Use the same SQLite provider family as the other projects, with schema migrations, foreign keys, transactions, backups and local user-selected data locations. Windows x64/ARM64 publication is intended; test native serial and SQLite dependencies on both physical architectures before claiming support. No network required during normal use; dependencies may be needed at build time. WinForms is familiar for maintenance; keyboard navigation, visible focus, accessible names, readable font scaling and text statuses (not just colors) are required. Console first to reduce friction at the bench.

## Proposed layout (add projects only as required)

```
src/Yarrs.Core/            # UID protocol now; later domain and registration logic
src/Yarrs.Reader/          # USB serial + simulator console bench app
src/Yarrs.Serial/          # shared serial reader transport
src/Yarrs.Storage/         # SQLite registration persistence and backups
src/Yarrs.Storage/Archive.cs # current Drag/YATSS file adapters
src/Yarrs.Win/             # Windows Forms registration UI
tests/Yarrs.Tests/         # automated test harness, like sibling protocol tests
YARRSMC/                  # standalone RC522 reader sketch (shared naming convention)
docs/                     # architecture, hardware, integration notes
tools/                    # build/development tooling
```

The hybrid layout deliberately follows the Drag and YATSS convention for the microcontroller sketch while retaining isolated application projects under `src/` and tests under `tests/`. Future restructuring of Drag/YATSS is a separate, optional effort; it should preserve build, publish, firmware packaging, and test behavior.

## Incremental milestones

1. **Reader proof:** parser, simulator, console serial host, firmware and wiring. Bench acceptance: same UID for repeated presentations, two different tags distinguishable, malformed message rejected, no hard dependency on hardware for development. Confirm real hardware before adding database complexity.
2. **Registration:** implement SQLite tables for Racer (permanent GUID, name/nickname, optional contact), Credential (type/normalized UID, activated/revoked history, unique active ownership), event/day, class and Registration (unique event/class/racer, plus optional per-car entries for Drag). Lost cards are revoked/replaced, not reassigned silently. UI: scan or manual search, welcome, select class, confirm attendance, export roster. Test duplicate registration, card replacement, backup/restore and manual operation. Contact data stays local; no contact details in public race exports by default.
3. **Historical import and integration:** implement adapters based on [export review](INTEGRATION.md); start with JSON preview and idempotent transaction; add synthetic historical/current schema fixtures, conflict handling, aliases, then CSV where information is sufficient. Agree roster IDs and any optional backward-compatible export extensions before touching sibling apps. No requirement for a local API initially.
4. **Statistics:** track/configuration/class/discipline scoped personal bests; official finishes, attendance and lap/run consistency, CSV reports. Test exclusions (simulated, void, untimed, incomplete, ineligible). Distinguish registration attendance from participation and entry-level from racer-level results. Verify against official source reports.

## Decisions to confirm

* Use ESP32-C6-WROOM-1 for the initial reader (user has connected this board); support Pico/H and Pico 2 W as alternatives. All use 3.3 V logic.
* MIT licensing adopted to match Drag and YATSS.
* Whether a single database lives at the track or multiple registration stations will eventually synchronize. Defer network/multi-station handling until one local station works.
* Track/class naming and Drag multiple-car registration rules need real track workflow feedback.
