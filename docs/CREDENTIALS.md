# Credentials and future readers

A racer keeps one permanent racer ID. A racer may have several active credentials. Registrations and results continue to use the racer ID. Operators can always select a racer manually.

## Reader contract

A reader adapter delivers a Yarrs.Core CredentialKey to MainForm.HandleScan on the UI thread. The serial reader and simulator both use CredentialKey.Rfid(uid). The YARRS-RFID 1 wire format is unchanged.

| Field | Meaning | RFID | Example future device |
| --- | --- | --- | --- |
| Kind | Stable lowercase provider or technology name | rfid | fingerprint |
| Scope | Namespace shared by readers using the same enrollment records | global | club-enrollments-2 |
| Identifier | Provider-issued reference | 00A1B2C3 | enrollment-395 |

Kind accepts up to 32 lowercase ASCII letters, digits or hyphens. Scope and identifier are case-sensitive printable ASCII tokens of 1–128 characters without spaces. RFID UIDs have 4, 7 or 10 bytes and retain leading zeros. YARRS normalizes them to uppercase.

RegistrationStore.FindRacer matches the complete key against active assignments. AssignCredential associates a key with a confirmed racer. Passing an existing credential row ID replaces an active credential of the same kind for that racer in one transaction. RevokeCredential ends the local association and preserves history. The desk only offers unknown RFID scans for manual card assignment.

## Adding a fingerprint reader later

1. Choose a reader or local service that handles enrollment and matching itself. Keep images and biometric templates out of YARRS, including logs, backups and exports. Only pass an opaque enrollment reference after a successful match. A failed match must never produce a key.
2. Use a stable enrollment database scope independent of COM port. Give each enrollment a fresh reference. A reusable device slot alone could identify the previous owner. Change scope after a database reset and reconcile assignments before resuming scans.
3. Add an explicit operator enrollment flow that confirms the racer before calling AssignCredential. Handle deletion on the device separately from local revocation. Keep manual registration available.

Only RFID hardware is supported today. Tests use synthetic references for a second kind of credential.

## Upgrading

Close other copies of YARRS first. Opening a recognized version 1 through 5 database creates a sibling backup named like `yarrs.sqlite.before-v6-<unique-id>.sqlite` before migration. Existing cards become global RFID credentials with the same assignment IDs, owners and timestamps. Keep the backup for rollback. To use an older application, open a copy of that backup with the matching release. Changes made after the upgrade will be absent from the backup.