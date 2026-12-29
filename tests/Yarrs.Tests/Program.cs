using Yarrs.Core;
using Yarrs.Storage;
using Microsoft.Data.Sqlite;

int passed = 0;
void Check(bool condition, string name)
{
    if (!condition) throw new Exception("FAIL: " + name);
    passed++;
    Console.WriteLine("PASS: " + name);
}

Check(ReaderProtocol.Parse("TAG 00a1b2c3") == new ReaderMessage(ReaderMessageKind.Tag, "00A1B2C3"), "4-byte UID, leading zero and case");
Check(ReaderProtocol.Parse("TAG 00112233445566").Kind == ReaderMessageKind.Tag, "7-byte UID");
Check(ReaderProtocol.Parse("TAG 00112233445566778899").Kind == ReaderMessageKind.Tag, "10-byte UID");
foreach (var bad in new[] { "TAG ", "TAG GG112233", "TAG 0123456", "TAG 00:11:22:33", "TAG 00112233 ", "TAG 0011223344" })
    Check(ReaderProtocol.Parse(bad).Kind == ReaderMessageKind.Invalid, "Reject " + bad);
Check(ReaderProtocol.Parse("YARRS-RFID 1").Kind == ReaderMessageKind.Ready, "Ready banner");
Check(ReaderProtocol.Parse("YARRS-RFID 2").Kind == ReaderMessageKind.Error, "Unsupported version");
Check(ReaderProtocol.Parse("ERR RC522_NOT_FOUND").Kind == ReaderMessageKind.Error, "Reader error");
Check(ReaderProtocol.Parse("debug 00112233").Kind == ReaderMessageKind.Diagnostic, "Diagnostic not a scan");
var framer = new ReaderFramer();
var messages = new List<ReaderMessage>();
foreach (var c in "TAG 00A1B2") Check(framer.Push(c) is null, "No premature frame: " + c);
foreach (var c in "C3\r\nTAG 00112233\n") if (framer.Push(c) is { } msg) messages.Add(msg);
Check(messages.SequenceEqual(new[] { new ReaderMessage(ReaderMessageKind.Tag, "00A1B2C3"), new ReaderMessage(ReaderMessageKind.Tag, "00112233") }), "Split and consecutive CRLF/LF frames");
messages.Clear();
foreach (var c in new string('X', 150) + "\nTAG 00a1b2c3\n") if (framer.Push(c) is { } msg) messages.Add(msg);
Check(messages.Count == 2 && messages[0].Kind == ReaderMessageKind.Invalid && messages[1].Kind == ReaderMessageKind.Tag, "Oversized frame rejected and next frame recovered");
messages.Clear();
foreach (var c in "TAG 0011\0\nTAG 00112233\n") if (framer.Push(c) is { } msg) messages.Add(msg);
Check(messages.Count == 2 && messages[0].Kind == ReaderMessageKind.Invalid && messages[1].Kind == ReaderMessageKind.Tag, "Non-ASCII frame rejected and next frame recovered");
Check(ReaderProtocol.Parse("INFO RC522_READY VERSION=0x92").Kind == ReaderMessageKind.Diagnostic, "Ready diagnostic is not a tag");

void Throws<T>(Action action, string name) where T : Exception
{
    try { action(); }
    catch (T) { Check(true, name); return; }
    Check(false, name);
}

var dbPath = Path.Combine(Path.GetTempPath(), $"yarrs-test-{Guid.NewGuid():N}.sqlite");
var backupPath = Path.Combine(Path.GetTempPath(), $"yarrs-backup-test-{Guid.NewGuid():N}.sqlite");
try
{
    var store = new RegistrationStore(dbPath);
    var alice = store.SaveRacer(null, " Test, Racer ", "A\"lice", "private@example.invalid");
    var bob = store.SaveRacer(null, "Test, Racer", "Bob", "");
    Check(alice.Id != bob.Id && alice.Name == bob.Name, "Duplicate names have permanent distinct IDs");
    Throws<ArgumentException>(() => store.SaveRacer(null, " ", "", ""), "Reject empty racer name");
    store.AssignCredential(alice.Id, "00a1b2c3");
    store.AssignCredential(alice.Id, "01020304");
    store.AssignCredential(bob.Id, "AABBCCDD");
    Check(store.FindRacerByUid("00A1B2C3")?.Id == alice.Id && store.Credentials(alice.Id).Count == 2, "Recognize canonical UID and multiple cards");
    Check(store.FindRacerByUid("11223344") == null, "Unknown UID has no racer");
    Throws<ArgumentException>(() => store.AssignCredential(alice.Id, "BAD"), "Invalid credential rejected");
    Throws<InvalidOperationException>(() => store.AssignCredential(bob.Id, "00a1b2c3"), "One active owner per UID");
    var old = store.Credentials(alice.Id).Single(x => x.Uid == "00A1B2C3");
    Throws<InvalidOperationException>(() => store.AssignCredential(alice.Id, "AABBCCDD", old.Id), "Replacement cannot claim another racer's card");
    Check(store.FindRacerByUid(old.Uid)?.Id == alice.Id, "Failed replacement preserves old active card");
    var day = store.CreateEvent("Test event", new DateOnly(2026,12,29), "Test track");
    var other = store.CreateEvent("Other event", new DateOnly(2026,12,29), "Test track");
    var drag = store.CreateClass(day.Id, "Bracket", "Drag");
    var circuit = store.CreateClass(day.Id, "GT", "Circuit");
    var otherClass = store.CreateClass(other.Id, "GT", "Circuit");
    Throws<ArgumentException>(() => store.CreateClass(day.Id, "Unknown", "Other"), "Reject unknown discipline");
    Throws<SqliteException>(() => store.CreateClass(day.Id, "bracket", "Drag"), "Duplicate class label rejected within event and discipline");
    Check(store.Register(day.Id, drag.Id, alice.Id), "First registration accepted");
    Check(!store.Register(day.Id, drag.Id, alice.Id), "Duplicate registration is a no-op");
    Check(store.Register(day.Id, circuit.Id, alice.Id), "Racer can register in multiple classes");
    Check(store.Register(day.Id, drag.Id, bob.Id), "Manual registration for another racer");
    Throws<SqliteException>(() => store.Register(day.Id, otherClass.Id, alice.Id), "Cannot register class belonging to a different event");
    Throws<SqliteException>(() => store.Register(day.Id, drag.Id, Guid.NewGuid()), "Cannot register nonexistent racer");
    store.AssignCredential(alice.Id, "05060708", old.Id);
    Check(store.FindRacerByUid(old.Uid) == null && store.FindRacerByUid("05060708")?.Id == alice.Id, "Replacement revokes old UID, preserves racer ID");
    Check(store.Credentials(alice.Id).Single(x => x.Id == old.Id).RevokedUtc != null, "Revoked credential history retained");
    Check(store.Roster(day.Id).Count == 3, "Registration history survives replacement");
    var otherCard = store.Credentials(alice.Id).Single(x => x.Uid == "01020304");
    store.RevokeCredential(alice.Id, otherCard.Id);
    Check(store.FindRacerByUid(otherCard.Uid) == null, "Revoked credentials cannot identify a racer");
    var renamed = store.SaveRacer(alice.Id, "Test, Racer", "=formula", "private@example.invalid");
    Check(renamed.Id == alice.Id && store.Roster(day.Id).Count(x => x.RacerId == alice.Id) == 2, "Edit does not create a new identity");
    var csv = store.RosterCsv(day);
    Check(csv.Contains("EventId,EventName,EventDate,Track,ClassId,ClassName,Discipline,RacerId") && csv.Contains(alice.Id.ToString("D")) && csv.Contains("\"Test, Racer\"") && csv.Contains("\"'=formula\"") && !csv.Contains("private@example.invalid") && !csv.Contains("05060708"), "Roster CSV escapes labels, includes IDs and omits contact and UID");
    Check(store.Unregister(day.Id, circuit.Id, alice.Id) && !store.Unregister(day.Id, circuit.Id, alice.Id), "Remove a single class registration without deleting racer");
    var reopened = new RegistrationStore(dbPath);
    Check(reopened.Roster(day.Id).Count == 2 && reopened.FindRacerByUid("05060708")?.Id == alice.Id, "Database persists across reopen");
    store.Backup(backupPath);
    var restored = new RegistrationStore(backupPath);
    Check(restored.Roster(day.Id).SequenceEqual(reopened.Roster(day.Id)) && restored.Credentials(alice.Id).SequenceEqual(reopened.Credentials(alice.Id)), "Backup preserves registration and credential history");
    Throws<InvalidOperationException>(() => store.Backup(backupPath), "Backup refuses unintended overwrite");
}
finally
{
    File.Delete(dbPath);
    File.Delete(backupPath);
}
Console.WriteLine($"{passed} checks passed.");
