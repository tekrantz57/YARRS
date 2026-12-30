# Running the race desk

Use a Windows machine with the .NET 10 desktop runtime. From the repository root with the SDK installed, try a separate database first.

```powershell
dotnet run --project src/Yarrs.Win -- --db .\artifacts\bench.sqlite
```

Without the override, the database is %LOCALAPPDATA%\YARRS\yarrs.sqlite. Schema version 6 upgrades recognized version 1 through 5 databases in a transaction after saving a backup beside the original. See [credentials and future readers](CREDENTIALS.md). When upgrading version 1, existing track names and discipline/class names are grouped case-insensitively and existing events use the configuration Standard. Check that assumption before using historical data. Use one operator per database. Close older versions first.

## Racer registration

Find someone by name or scan a known card to see their record. This page never enters anyone in a race. For a new racer, click New racer and save their name. Nickname and contact are optional.

Scan an unknown card, select or create its owner, then click Assign card. Check the UID before saving. The scan expires after 30 seconds. If necessary, scan again and reselect the owner. Replace card retires the selected active card and adds its replacement together. Revoke credential retires just that credential. Use for race registration carries the selected racer to the sign-in sheet for manual confirmation.

### Garage

Select a racer, then Add car or Edit car. A name or number is required and unique within this garage. Choose Drag or Circuit. The optional default dial-in for Drag uses seconds from 0.100 through 60.000 in 0.001 increments, for example 1.250. Leave it blank for racers who set their dial-in each pass. The default is per car across tracks. Changing it does not change race results.

Existing cars appear as Unclassified. Use Edit car to classify them before the next entry. Old registrations and saved defaults survive the upgrade. Renaming a car preserves its ID and updates the name shown on registration rosters. Imported archives still use the names supplied by the timing system and are not automatically linked to garage IDs.

Select a car and choose **Retire car** to hide it from the garage and new registrations. Existing entries stay on their rosters and in exports. To bring it back, check **Show retired**, select the car marked **[Retired]**, then choose **Restore car**. Its owner, ID, name and preferences stay the same. Retired names remain reserved within that racer's garage.

## Race setup

Start here to select an event or create one with New event. Enter the date, track and configuration. Use consistent names for future events. Add each class with discipline Drag or Circuit. Choose Open race registration.

## Race registration

The event is at the top. The roster appears beside the sign-in controls.

* **One class at a time.** Check exactly one class and turn on Register on scan. A single available class is already checked. Each recognized fob immediately adds that racer to the class, displays the outcome and leaves the desk ready for the next racer. The roster shows just that class. Scanning again reports an existing entry. A card held through a reader reset may be reported again.
* **Manual entry, multiple classes or cars.** Leave Register on scan off. Scan a card or choose the racer manually. Check classes of one discipline before choosing cars. The picker shows only that discipline, lists preferred class matches first and sets the discipline when adding a car. Different preferred classes are allowed. Enter Drag and Circuit cars separately. Attendance without cars can still cover both disciplines. Click Use checked cars, then Register. Every checked car enters every checked class. For different lineups register each class separately. Registering adds entries and keeps existing ones. One-scan mode only registers attendance and never guesses a car. A racer counts once per class. Finish or cancel before switching racers.
* **Unknown cards.** An unknown RFID scan opens Racer registration. Assign the card, then use the button to return the racer to the sign-in sheet. Confirm their race entry separately.
* **Changing tasks.** Leaving this page switches off Register on scan and clears the current racer and car. Scans during dialogs, race setup, results and settings are ignored. Selecting a racer manually also switches off automatic sign-in.
* **Roster.** Turn off Register on scan to see the full event. Removing a registration also removes its car entries. Event CSV always exports the whole event, including car labels and configuration. It omits contact and credential information. Drag cars CSV exports one row per entered drag car per class, including the stable IDs and optional DefaultDialMs. Racers without a car entry appear only in the event roster. This separate CSV is for manual use. Drag does not yet load these defaults.

## Settings

For Pico, Pico H and Pico 2 W, check **Native USB DTR** before connecting. Leave it unchecked for the ESP32-C6 UART bridge. Close other programs holding the port. A verified port is remembered in a .reader.json file alongside the database. Reconnection on startup is optional. After unplugging USB, refresh ports and connect again. Simulate scan opens Race registration in confirmation mode. Use a bench database for experiments.

Use Back up database to save a separate file. Protect backups as personal data. To test recovery, run the app against a separate copy with --db. To roll back an upgrade, close the application, preserve the upgraded file separately, and open a copy of the pre-upgrade backup with the older software.

## Results and statistics

Open Import race data with an event that supplies the correct track, configuration and class. The source timestamp stays with the imported race. Attendance stays independent. Use one consistent installation name for each source database.

Prefer JSON. A matching YATSS receipt is checked against the selected file. For CSV, use a completed Drag table or a complete YATSS _results.csv table. CSV cannot provide circuit lap samples. Combined Distance requires JSON. Verify completeness and names against the official report before importing. The preview offers previous source-name matches or unique name suggestions. Review every mapping, especially namesakes. For missing racers use Racer registration and reopen the preview. Identical names inside one Drag export cannot distinguish different people. Do not import ambiguous archives.

The official checkbox defaults off. Only enable it for verified real races. Simulated and mixed Drag tournaments are excluded. Exact duplicates are ignored. A changed archive, other format or possible collision is blocked for review. There is no automatic replacement or upgrade from CSV to JSON. Take a backup before bulk imports. The original bytes remain in SQLite.

Statistics offers exportable race history, personal bests and attendance with an optional racer filter. History includes excluded imports. Personal bests groups official results by racer, track configuration, class, discipline, format and reported car. Drag uses legal non-bye runs for timing, and reports the tournament winner only. Circuit lap consistency is population standard deviation in milliseconds for timed fastest-lap-eligible samples. Combined Distance uses the supplied standings order and reports racing laps separately from the official fractional scoring stored in the archive. Attendance counts distinct registered events.
