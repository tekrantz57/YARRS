# Running the race desk

Use a Windows machine with the .NET 10 desktop runtime. From the repository root with the SDK installed, try a separate database first.

```powershell
dotnet run --project src/Yarrs.Win -- --db .\artifacts\bench.sqlite
```

Without the override, the database is %LOCALAPPDATA%\YARRS\yarrs.sqlite. Schema version 7 upgrades recognized version 1 through 6 databases in a transaction after saving a backup beside the original. See [credentials and future readers](CREDENTIALS.md). When upgrading version 1, existing track names and discipline/class names are grouped case-insensitively and existing events use the configuration Standard. Check that assumption before using historical data. Use one operator per database. Close older versions first.

## Self-service

On first use, a director must choose **Set director PIN** and enter a shared 4 to 12 digit PIN twice. There is no factory PIN. Do this before leaving the computer unattended. The PIN is specific to the database. Keep it somewhere safe. A database backup includes its PIN settings. Protect the Windows account and backup files separately.

On later starts the public sheet opens on today's date. It shows races across tracks, their status and registration counts. A known fob signs its owner into a single open race immediately when that is the only race scheduled. A second scan shows the existing registration. For multiple races, check any combination or **Select all open**, then **Save changes**. Racers can return later and add another race or an eligible car. Uncheck an entry or use **Withdraw**, review the change and confirm. Withdrawing removes car entries and preserves withdrawal history. Cancel or 45 seconds of inactivity clears the session. Unknown cards direct visitors to the desk.

## Race Director

Choose **Race Director** and enter the shared PIN. Use **Settings** to change the PIN and idle time (default five minutes). Choose **Return to self-service** before stepping away. The PIN protects the application controls. Use a dedicated Windows account for an unattended computer.

For a walk-in, choose the event, open **Racer registration**, find the person or choose **New racer**, leave the card blank and choose **Save and register**. Check races and save. The racer record remains available on future visits. Only a director can enroll racers and assign or replace credentials.

## Staffed registration

In **Race Director → Race setup**, select an event and choose **Staffed registration**. This locks the director tools and opens the selected date across tracks. Only start this mode at a supervised counter. The operator can change open entries for anyone in the racer directory without knowing the PIN.

- Scan an assigned fob, or choose an existing racer by name and click **Open racer**. A scan alone never registers anyone in staffed mode.
- For a single open race, review the preselected race and click **Register**. For several races, check the desired entries and click **Save changes**. Cars are optional.
- To withdraw someone, open their record, uncheck the race or choose **Withdraw**, then confirm. Closed or started races require the director. Completed races stay locked.
- After 45 seconds of inactivity, the current selection clears and the staffed counter stays open. Choose **Return to self-service** before leaving it unattended. To enroll a new racer, issue a fob, change setup or access settings, click **Race Director** and enter the PIN.

## Racer registration

Find someone by name or scan a known card to see their record. This page never enters anyone in a race. For a new racer, click New racer and save their name. Nickname and contact are optional.

In **New racer** or **Edit racer**, scan one or more cards while the dialog is open. Verify each UID marked **Add on save**. There is no countdown. For manual entry, type a UID and click **Add UID**. A card assigned to someone else shows its owner and stays with that racer.

**Remove** drops a pending addition. **Revoke** marks an active card for retirement. To replace a card, mark the old one for revocation and scan the new one. Review the list and choose **Save** to apply the changes together or **Cancel** to discard them. The separate Revoke button on the directory page still takes effect on confirmation.

An unknown scan from either registration page opens **New racer** with the card already listed. Enter a new name or use **Assign to** to select an existing racer. After saving, **Use for race registration** carries the racer to the sign-in sheet for manual confirmation.

### Garage

Select a racer, then Add car or Edit car. A name or number is required and unique within this garage. Choose Drag or Circuit. The optional default dial-in for Drag uses seconds from 0.100 through 60.000 in 0.001 increments, for example 1.250. Leave it blank for racers who set their dial-in each pass. The default is per car across tracks. Changing it does not change race results.

Existing cars appear as Unclassified. Use Edit car to classify them before the next entry. Old registrations and saved defaults survive the upgrade. Renaming a car preserves its ID and updates the name shown on registration rosters. Imported archives still use the names supplied by the timing system and are not automatically linked to garage IDs.

Select a car and choose **Retire car** to hide it from the garage and new registrations. Existing entries stay on their rosters and in exports. To bring it back, check **Show retired**, select the car marked **[Retired]**, then choose **Restore car**. Its owner, ID, name and preferences stay the same. Retired names remain reserved within that racer's garage.

## Race setup

Choose **New event** or **Copy event**. Enter the date, select or type a track and configuration, and check reusable classes. Copying starts with the source track and active classes, today's date and an empty roster. For three races at different tracks, create three events with the same date. **Open day in self-service** shows all events on that date until another date is selected or the app restarts.

Use **Manage classes** to add, correct, retire or restore class names. Corrections apply to historical labels as well. Delete only unused classes. **Remove unused** detaches a class from an event without deleting it from the library.

Select a class and use **Set status**. Open lets racers make changes. Closed allows director overrides with confirmation. In progress permits director withdrawals only. Completed permanently locks the roster. **Open race registration** opens the director desk for one event.

## Race registration

Choose **All races** for the selected racer or **Edit race day** on a roster row to manage the whole date. **Withdraw selected** removes a single entry after confirmation. The event is at the top. The roster appears beside the sign-in controls.

* **One class at a time.** Check exactly one class and turn on Register on scan. A single available class is already checked. Each recognized fob immediately adds that racer to the class, displays the outcome and leaves the desk ready for the next racer. The roster shows just that class. Scanning again reports an existing entry. A card held through a reader reset may be reported again.
* **Manual entry, multiple classes or cars.** Leave Register on scan off. Scan a card or choose the racer manually. Check classes of one discipline before choosing cars. The picker shows only that discipline, lists preferred class matches first and sets the discipline when adding a car. Different preferred classes are allowed. Enter Drag and Circuit cars separately. Attendance without cars can still cover both disciplines. Click Use checked cars, then Register. Every checked car enters every checked class. For different lineups register each class separately. Registering adds entries and keeps existing ones. One-scan mode only registers attendance and never guesses a car. A racer counts once per class. Finish or cancel before switching racers.
* **Unknown cards.** An unknown RFID scan turns off automatic registration and opens New racer. Save the card with the correct owner, then click Use for race registration. Confirm their race entry separately.
* **Changing tasks.** Leaving this page switches off Register on scan and clears the current racer and car. Only the racer editor accepts scans during a dialog. Race setup, results and settings ignore scans. Selecting a racer manually also switches off automatic sign-in.
* **Roster.** Turn off Register on scan to see the full event. Removing a registration also removes its car entries. Event CSV always exports the whole event, including car labels and configuration. It omits contact and credential information. Drag cars CSV exports one row per entered drag car per class, including the stable IDs and optional DefaultDialMs. Racers without a car entry appear only in the event roster. This separate CSV is for manual use. Drag does not yet load these defaults.

## Settings

For Pico, Pico H and Pico 2 W, check **Native USB DTR** before connecting. Leave it unchecked for the ESP32-C6 UART bridge. Close other programs holding the port. A verified port is remembered in a .reader.json file alongside the database. Reconnection on startup is optional. With reconnection enabled, YARRS also retries the remembered port after a reader disconnect. If Windows assigns a different port, refresh and connect manually. Clicking Disconnect pauses retries. Simulate scan opens Race registration in confirmation mode. Use a bench database for experiments.

Use Back up database to save a separate file. Protect backups as personal data. To test recovery, run the app against a separate copy with --db. To roll back an upgrade, close the application, preserve the upgraded file separately, and open a copy of the pre-upgrade backup with the older software.

## Results and statistics

Open Import race data with an event that supplies the correct track, configuration and class. The source timestamp stays with the imported race. Attendance stays independent. Use one consistent installation name for each source database.

Prefer JSON. A matching YATSS receipt is checked against the selected file. For CSV, use a completed Drag table or a complete YATSS _results.csv table. CSV cannot provide circuit lap samples. Combined Distance requires JSON. Verify completeness and names against the official report before importing. The preview offers previous source-name matches or unique name suggestions. Review every mapping, especially namesakes. For missing racers use Racer registration and reopen the preview. Identical names inside one Drag export cannot distinguish different people. Do not import ambiguous archives.

The official checkbox defaults off. Only enable it for verified real races. Simulated and mixed Drag tournaments are excluded. Exact duplicates are ignored. A changed archive, other format or possible collision is blocked for review. There is no automatic replacement or upgrade from CSV to JSON. Take a backup before bulk imports. The original bytes remain in SQLite.

Statistics offers exportable race history, personal bests and attendance with an optional racer filter. History includes excluded imports. Personal bests groups official results by racer, track configuration, class, discipline, format and reported car. Drag uses legal non-bye runs for timing, and reports the tournament winner only. Circuit lap consistency is population standard deviation in milliseconds for timed fastest-lap-eligible samples. Combined Distance uses the supplied standings order and reports racing laps separately from the official fractional scoring stored in the archive. Attendance counts distinct registered events.
