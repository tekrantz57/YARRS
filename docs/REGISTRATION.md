# Phase 2: Windows racer registration

## Verification status

2026-12-29: Windows Forms, storage and shared serial projects built with zero warnings/errors; the refactored console also built and its simulated scan worked. All 53 automated checks passed (RFID framing plus SQLite identity, ownership, registration, CSV, backup and persistence). The existing console was left running, so its rebuilt binary was verified in a separate artifacts directory instead of overwriting in-use files. The interactive GUI workflow with COM16, accessibility/layout on the actual Windows display, sustained RFID recovery and native ARM64 execution still need bench verification. Drag and YATSS were not changed.

## Start with a separate test database

From the repository root, close the Arduino monitor or RFID console before connecting the GUI to COM16:

```powershell
dotnet run --project src/Yarrs.Win -- --db .\artifacts\bench.sqlite
```

Without `--db`, YARRS uses `%LOCALAPPDATA%\YARRS\yarrs.sqlite` (under the current Windows account). There is no network connection, and no changes to Drag or YATSS databases. Database location is shown in the application footer.

## Bench walkthrough

1. Select COM16 and Connect. Leave Native USB DTR unchecked when using the ESP32-C6 UART connection. Alternately enter a fictional UID in Simulate UID and click Scan; manual registration does not require a reader.
2. Scan the first tag. An unknown UID is displayed and the previous racer selection is cleared. Click New racer, enter a name (nickname/contact optional), and save. Click Assign UID; the last scanned UID is prefilled. Check the racer and UID in the dialog and save.
3. Scan again. The same racer is selected and welcomed. The app does not automatically register attendance or pick a class. Select manually using name or nickname search if the reader is absent. Short IDs beside names distinguish racers with identical names; the permanent database key is the full GUID.
4. Create a race-day event with a descriptive name, local date and track name. Add classes using the Drag or Circuit discipline. Select the appropriate class and Register racer. Register again: the duplicate should be rejected as already registered. Select another class and register the same racer: both entries should be present, but attendance counts that racer only once for the event.
5. Scan a different unassigned tag. Select the original racer, select an active old credential from Credential history, then Replace card. Confirm the prefilled UID or enter it manually. The action revokes the previous credential and assigns the new one in an atomic transaction; if the new UID already belongs to anyone, the original card is left active. To associate multiple active cards, use Assign UID instead. Revoke card is available for lost cards without a replacement. Never register a racer solely from an unknown UID.
6. Export roster CSV and inspect the contents. Remove an erroneous registration by selecting its row and confirming removal. Restart the app with the same database path, choose the event again and make sure racer identities, registration and RFID history persisted.

The same reader framing logic is shared by console and GUI. The GUI runs serial I/O on a background thread, and database operations are only invoked on the UI side. It ignores scans while a modal data-entry or confirmation dialog is open; re-present the card afterward. Disconnection does not prevent manual registration. The last verified reader port (successful tag or reader-ready hardware diagnostic) and DTR option are saved beside the selected database in a `.reader.json` settings file; if that port exists on the next launch and Reconnect on startup is checked, YARRS attempts to reopen it. Uncheck the option to prevent startup reconnection. No automatic retries after a deliberate disconnect or unplug during the session; Refresh ports and Connect again. If using a different database for bench testing, its port settings are independent.

## Schema and data scope

Version 1 includes permanent GUID racer IDs, optional nickname/contact, active/revoked UID history, race-day GUID, a track label, event-specific classes with an explicit discipline, and registration rows uniquely keyed by event/class/racer. The database enforces foreign keys, unique active UID ownership, and event/class consistency. Racer names may be duplicated; edits preserve identity. SQLite schema versions are checked and unsupported versions rejected.

At this stage, classes represent race-day registration choices rather than a globally curated performance class taxonomy; track is a label, not yet a permanent track/configuration ID. Add those reference models during integration design rather than treating labels as final performance IDs. Registration rows indicate confirmed event/class entry, not imported racing results. No car-specific entries, payments, historical import, networking or automatic integration are implemented. A deleted (removed) registration is a correction, not a full audit trail of attendance changes. Credential revocations do retain history.

## Roster export

CSV includes EventId, EventName, EventDate, Track, ClassId, ClassName, Discipline, RacerId, RacerName, Nickname, RegisteredUtc. Each row is one class registration; a racer with multiple classes has multiple rows. It excludes RFID IDs and private contact information. User-entered spreadsheet formula-like values are prefixed with an apostrophe in CSV for spreadsheet safety. This is a preliminary human-readable attendance export, not yet an agreed Drag/YATSS import format. No existing export formats are changed.

## Backup and restore

Use Back up database to save a consistent SQLite backup to a new filename while YARRS is open. Backups contain all records including contact details and RFID history; protect them accordingly. For a non-destructive restore test, open another invocation using `--db` pointing at a **copy** of the backup. To restore the normal database, first exit all YARRS instances, preserve the current original database, then replace it with the selected verified backup. Do not copy a live database directly, and do not use a test database for actual race attendance. Automatic scheduled backups and in-app restore are not yet implemented.
