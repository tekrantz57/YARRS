# Existing race exports: review and integration proposal

## Implementation status

See [operator notes](REGISTRATION.md) for current behavior. The design below includes longer-term goals. Manual preview and transactional import support the inspected Drag tournament and YATSS report shapes. The local Drag v2 and YATSS v1/v4 examples were checked with their CSV counterparts. Other versions and Combined Distance need additional field testing. The importer checks the selected YATSS file against a matching receipt. Conflicts are blocked. Automatic correction, cross-format upgrades and automatic roster synchronization remain future work. Current mappings are operator-confirmed local aliases because the inspected exports lack permanent racer IDs.

## Evidence reviewed (2026-12-29)

Read-only review of local sibling repositories:

* Drag `a84b4ee2235c529b0685ea83f2582efe165d2d9c`: `dragWin/TournamentReportArchiveWriter.cs`, `TournamentModels.cs`, `TournamentReportWriter.cs`, `RaceRepository.cs`, existing protocol-test export assertions.
* YATSS `501b939c87d8b2e532f0a16f4fbe365e76908cb5`: `YATSSWin/YATSS/RaceArchiveWriter.cs`, `HeatRaceController.cs`, `AtomicRaceExports.cs`, `docs/RACE_DATA_EXPORT.md`, archive/export-recovery tests.

Inspected actual local JSON and matching CSV headers/row counts (not copied into this repo because they may contain racer information):

| Source | Samples examined | Current writer |
| --- | --- | --- |
| Drag | Schema 2 completed demo tournament from Oct 7, 2026, 14 JSON and CSV rows | Schema 3 |
| YATSS | Schema 1 July 24, 2026 heat race (10 racers, 80 CSV results rows, 918 JSON/CSV laps); schema 4 Oct 19, 2026 Lap Finish (8 racers, 8 CSV results rows, 63 JSON/CSV laps, completion receipt) | Schema 5 |

Drag reports: `%LOCALAPPDATA%\dragWin\Reports`. YATSS reports: `%USERPROFILE%\Documents\YATSS Race Reports`. No actual sample for either current schema was located in those report folders; inspect writer/test sources and generate synthetic fixtures before claiming current-version coverage.

## What already exists

### Drag

JSON envelope `schemaVersion`, `applicationVersion`, `exportedAt`, `tournamentReport`. The latter contains `tournament` (`id` local numeric, `name`, `laneCount`), `status`, `createdAt`, `rows`, computed `winner` and (current schema) `hasSimulatedResults`. Rows identify round/heat/lane, racer and car names, dial in milliseconds, bye, legality, finishing order, advancement, confirmation timestamp, reaction/breakout/elapsed and interval times in microseconds, speed in hundredths of mph; schema 3 adds `source` (Controller, Simulated, Unknown).

CSV is one row per lane/entry, carries the tournament identifier, name, status, creation UTC and most result fields, and in schema 3 has `ResultSource`. Prefer JSON and accept CSV only as a separately tested, sufficient representation. Tournament ID is local to the originating database and does not identify the same race universally. Re-export names/timestamps may change. Draft/non-complete tournaments and simulated runs must not silently influence real performance stats. Legacy sources may be unknown; require confirmation before treating these as real results. A racer can have multiple cars; finishing position in a heat is not overall tournament placing.

### YATSS

JSON envelope `schemaVersion`, `applicationVersion`, `exportedAt`, `race`. `race` contains settings, track length in feet, lane information (zero-based indices), qualifying, ordered racer totals, lane/heat results, accepted laps and manual adjustments. Later schemas distinguish HeatRace, CombinedDistance and LapFinish (including ties, official fractional distance and confirmations), discarded reruns and independent groups; schema 5 also allows untimed qualifying crossings. Schema 1 uses `heatLengthMinutes`, newer schema 3+ uses `heatLengthSeconds`. Lap times are milliseconds; do not fabricate times for untimed laps or manual corrections; respect `fastestLapEligible`, exclude voided reruns, use official final standings for nonstandard formats.

CSV is a bundle: `_results.csv`, `_laps.csv`, `_qualifying.csv`, `_adjustments.csv`, optionally `_reruns.csv`, `_distance.csv` and `_distance_confirmations.csv`. CSV uses one-based lane numbers. Results-only CSV cannot reproduce all JSON semantics (particularly distance or lap-level statistics). The current production export plan puts a GUID into filename and `.yatss-export` receipt (including SHA-256 hashes), **not in the JSON envelope**. Older filenames can lack GUID. Receipt is published last; individual files are atomically replaced, not a single transaction across the bundle. Import complete verified bundles when a receipt is available. Legacy standalone JSON can be imported manually with preview.

## Initial integration: manual JSON import, then roster exchange

* No changes to existing racing applications or databases. No server or API dependency. Drag/YATSS continue normal independent operation.
* Use adapters in YARRS for the existing envelopes and explicit schema versions: Drag 1–3 and YATSS 1–5 are the accepted version ranges, with actual compatibility dependent on the required fields. Validate recognized shapes and required fields; reject unknown higher versions with an actionable message. Preserve original bytes and metadata for audit. Never silently interpret an unsupported field or substitute CSV for incomplete JSON.
* Preview each import: source installation, time, race format, names, proposed matches, track/configuration/class and real/demo/unknown status. Require explicit user resolution for ambiguous names and missing context. Historical names are not identities; retain event-local source aliases separately. Do not match solely by case-folding or create/merge racers without approval.
* Persist raw archive and normalized events/results in one SQLite transaction. A race-day registration event can contain many individual races/tournaments; model day/event IDs separately from source race IDs. Do not count imported participation as attendance automatically.
* A later YARRS roster export can carry stable GUIDs for race-day event, entry/class and racer plus display names; manual roster entry remains possible pending agreed changes to Drag/YATSS.

## Idempotency and conflicting imports

Use SHA-256 of original bytes to detect exact repeats (including renamed copies). Also calculate a versioned canonical scoring-payload hash, ignoring export timestamps and JSON object property order, so repeat exports with equivalent results are identified. Do not use filename or hash of whole JSON as the sole race identity. Verify YATSS receipt hash and associate its GUID when available. For Drag, namespace `(tournament.id, createdAt normalized UTC)` by a user-assigned source installation; for modern YATSS use receipt/filename event GUID, with receipt preferred and checked. For legacy YATSS lacking GUID, propose a candidate based on installation, local creation time, race name and format; treat uncertain matches as review, never automatically merge or insert when a collision could be a re-export. Do not implicitly assign local dates a time zone; record source offset/time zone when known.

Stable source identities and raw hashes need unique indexes. Same source identity and same canonical scoring data means no-op; same source identity with altered scoring data means conflict review (replace only with a deliberate audited action in a transaction, not append). A GUID-less export copied from another installation or exported as JSON and CSV may require manual linking. Compare compatible normalized identities and scoring data across formats rather than permitting independent format-specific duplicate statistics. CSV imports carry a coverage flag, can be upgraded by matching JSON, and cannot duplicate the underlying race. Never auto-merge distinct races with identical results based solely on a scoring hash. Keep import receipts separately from race records. Statistics should be derived from current accepted records, not incremented at import time.

## Missing metadata and future backward-compatible extensions

Both formats need permanent YARRS racer IDs (GUID), shared registration-event ID, independently stable source race ID, track ID, track-configuration ID, class ID, and source installation ID. Drag also needs distinguishing race/car entry IDs and track distance/configuration; YATSS track length alone is not a track identity, and Combined Distance event-local racer IDs are not permanent.

Proposed future change: append optional metadata and stable entry identifiers to JSON and append optional columns to CSV, preserving all existing fields, units and field meanings. Introduce no incompatible schema changes without a version bump and compatibility tests. For legacy imports, capture missing context at import rather than invent it. Race/circuit and drag records must never be pooled for personal-best calculations; compare only compatible discipline, track configuration, class, timing/eligibility rules and relevant car context.

## API versus files

Files are simplest now: already implemented, offline, inspectable, recoverable and no timing-path changes. Later a local API may make current roster lookup automatic and notify YARRS of completed result archives; the API should exchange the same versioned contracts/archives and use the same transactional import path. No sharing internal SQLite tables, no RFID or database I/O on timing threads, and no new transport until the roster workflow/contract is agreed.

## Racer and car overlap review

Reviewed the local Windows sources at Drag a84b4ee and YATSS 501b939. This is a proposed division of responsibilities. Both timing applications retain their independent data and setup workflows.

| Application | Current behavior | Recommended handoff |
| --- | --- | --- |
| YARRS | Permanent racer and car IDs, credentials, attendance, discipline, class preferences and optional defaults | Maintain these records at the desk and send only confirmed entries. |
| Drag | RacerCarManagerForm edits owners, cars and default dials. RaceRepository supports owner changes and retirement. TournamentSetupForm selects cars. TournamentPlanner penalizes owner conflicts in a heat. TournamentRunnerForm accepts per-heat overrides. | Match each entrant to a local racer and car. Preserve a single owner ID across all their cars. Keep scheduling, byes, actual dial-ins and results in Drag. |
| YATSS | EditUsers and AppDatabase maintain a case-insensitive list of names. HeatRaceSetup selects names and arranges starting lanes. No car registry appears in this flow. | Supply one distinct racer per class. Confirm same-name matches. Keep lane order and scoring in YATSS. |

Drag requires a default of 100 to 60000 milliseconds. Its editor starts at 10000 ms. An empty YARRS default should preserve an existing Drag value or prompt for a new one. Never silently assign the editor's initial value. The Drag cars CSV contains car entries only. Check for signed-in racers with no cars before using it.

Neither roster is automatically consumed today. There are no deployed installations to migrate. Plan to exchange stable racer and car IDs from the first integrated setup. Historical result files remain supported separately. Keep local keys scoped to their source installation. Names may suggest matches, but collisions require operator review. Use documented files and keep registration work outside timing.

YARRS supports reversible retirement. Ownership transfers are deferred. Drag's RaceRepository.UpdateCar changes racer_id and GetTournamentReport joins cars to current racers. A regenerated report can therefore attribute an old entry to a later owner. Preserve the original entrant, car label and race dial with each event before supporting ownership changes. Existing exported archives remain unchanged.