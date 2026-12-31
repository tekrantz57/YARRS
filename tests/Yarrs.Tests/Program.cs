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
    var old = store.Credentials(alice.Id).Single(x => x.Key.Identifier == "00A1B2C3");
    Throws<InvalidOperationException>(() => store.AssignCredential(alice.Id, "AABBCCDD", old.Id), "Replacement cannot claim another racer's card");
    Check(store.FindRacerByUid(old.Key.Identifier)?.Id == alice.Id, "Failed replacement preserves old active card");
    var fresh = CredentialKey.Rfid("BEEF0001");
    var taken = CredentialKey.Rfid("AABBCCDD");
    Throws<InvalidOperationException>(() => store.SaveRacer(null, "Rollback", "", "", [fresh, taken]), "Reject conflicting new racer cards");
    Check(!store.Racers().Any(r => r.Name == "Rollback") && store.FindRacer(fresh) == null, "No partial racer or card after failed save");
    Throws<InvalidOperationException>(() => store.SaveRacer(alice.Id, "Changed", "", "", [fresh, taken], [old.Id]), "Reject conflicting edited cards");
    Check(store.FindRacer(old.Key) == alice && store.FindRacer(fresh) == null, "Rollback name, card addition and revocation together");
    Throws<InvalidOperationException>(() => store.SaveRacer(bob.Id, bob.Name, "", "", [], [old.Id]), "Cannot revoke another racer's card in editor");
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
    Check(store.FindRacerByUid(old.Key.Identifier) == null && store.FindRacerByUid("05060708")?.Id == alice.Id, "Replacement revokes old UID, preserves racer ID");
    Check(store.Credentials(alice.Id).Single(x => x.Id == old.Id).RevokedUtc != null, "Revoked credential history retained");
    Check(store.Roster(day.Id).Count == 3, "Registration history survives replacement");
    var otherCard = store.Credentials(alice.Id).Single(x => x.Key.Identifier == "01020304");
    store.RevokeCredential(alice.Id, otherCard.Id);
    Check(store.FindRacerByUid(otherCard.Key.Identifier) == null, "Revoked credentials cannot identify a racer");
    var renamed = store.SaveRacer(alice.Id, "Test, Racer", "=formula", "private@example.invalid");
    Check(renamed.Id == alice.Id && store.Roster(day.Id).Count(x => x.RacerId == alice.Id) == 2, "Edit does not create a new identity");
    var csv = store.RosterCsv(day);
    Check(csv.Contains("EventId,EventName,EventDate,Track,ClassId,ClassName,Discipline,RacerId") && csv.Contains(alice.Id.ToString("D")) && csv.Contains("\"Test, Racer\"") && csv.Contains("\"'=formula\"") && !csv.Contains("private@example.invalid") && !csv.Contains("05060708"), "Roster CSV escapes labels, includes IDs and omits contact and UID");
    Check(store.Unregister(day.Id, circuit.Id, alice.Id) && !store.Unregister(day.Id, circuit.Id, alice.Id), "Remove a single class registration without deleting racer");
    var reopened = new RegistrationStore(dbPath);
    Check(reopened.Roster(day.Id).Count == 2 && reopened.FindRacerByUid("05060708")?.Id == alice.Id, "Database persists across reopen");
    Throws<ArgumentException>(() => new CredentialKey("rfid", "global", "slot1"), "Typed RFID still validates UIDs");
    Throws<ArgumentException>(() => new CredentialKey("rfid", "local", "05060708"), "No alternate RFID scope");
    Throws<ArgumentException>(() => new CredentialKey("test", "", "slot1"), "External enrollment needs a scope");
    var external = new CredentialKey("test", "db1", "05060708");
    var second = new CredentialKey("test", "db2", "05060708");
    store.AssignCredential(bob.Id, external);
    store.AssignCredential(alice.Id, second);
    Check(reopened.FindRacer(external)?.Id == bob.Id && reopened.FindRacer(second)?.Id == alice.Id &&
        reopened.FindRacerByUid("05060708")?.Id == alice.Id, "Type and scope isolate identical references");
    Throws<InvalidOperationException>(() => store.AssignCredential(alice.Id, external), "Duplicate scoped reference refused");
    var entry = store.Credentials(bob.Id).Single(c => c.Key == external);
    Throws<InvalidOperationException>(() => store.AssignCredential(bob.Id, "FFFFFFFF", entry.Id), "Card cannot replace external credential");
    var next = new CredentialKey("test", "db1", "Ab9");
    store.AssignCredential(bob.Id, next, entry.Id);
    Check(store.FindRacer(external) == null && store.FindRacer(next)?.Id == bob.Id &&
        store.FindRacer(new CredentialKey("test","db1","ab9")) == null, "External replacement preserves case");
    store.RevokeCredential(bob.Id, store.Credentials(bob.Id).Single(c => c.Key == next).Id);
    Check(store.FindRacer(next) == null && store.FindRacer(second)?.Id == alice.Id, "External revocation isolated");
    var desk=new DeskSession();
    Check(desk.Scan(CredentialKey.Rfid("05060708"),alice.Id,10) && desk.ScannedCredential==CredentialKey.Rfid("05060708"),"Scanned card selected");
    Check(!desk.Scan(CredentialKey.Rfid("AABBCCDD"),bob.Id,11) && desk.RacerId==alice.Id,"A second racer cannot take over");
    desk.Finish();
    desk.Scan(CredentialKey.Rfid("FFFFFFFF"),null,100);
    Check(desk.Pending(101)==CredentialKey.Rfid("FFFFFFFF") && desk.Pending(30100)==null,"Unknown card expires");
    desk.Invalidate();
    Check(desk.Pending(102)==null,"Invalidation clears pending UID");
    messages.Clear();
    foreach(char c in "YARRS-RFID 2\nTAG 01020304\nYARRS-RFID 1\nTAG 01020304\n")
        if(framer.Push(c) is { } parsed) messages.Add(parsed);
    Check(messages[1].Kind==ReaderMessageKind.Error && messages[3].Kind==ReaderMessageKind.Tag,"Protocol mismatch blocks subsequent tag until compatible banner");
    Throws<SqliteException>(()=>store.RegisterMany(day.Id,[circuit.Id,otherClass.Id],bob.Id),"Multi-class invalid request fails");
    Check(store.Roster(day.Id).Count==2,"Multi-class rollback");
    Check(store.RegisterMany(day.Id,[circuit.Id,drag.Id],bob.Id)==1,"Multi-class partial duplicate");
    var blue=store.SaveCar(bob.Id,null,"Blue","Drag","",null);
    var green=store.SaveCar(bob.Id,null,"Green","Drag","",null);
    store.RegisterCars(day.Id,[drag.Id],bob.Id,[blue.Id,green.Id]);
    Check(store.Roster(day.Id).Count==3 && store.Cars(day.Id,drag.Id,bob.Id).Split(',').Length==2,"Multiple cars without extra attendance");
    var revised=store.SaveCar(bob.Id,blue.Id,"Blue Camaro","Drag","Bracket",GarageCar.ParseDial("1.250"));
    Check(revised.Id==blue.Id && reopened.Garage(bob.Id).Contains(revised) && revised.DefaultDialMs==1250 &&
        store.Cars(day.Id,drag.Id,bob.Id).Contains("Blue Camaro"),"Rename keeps car identity and entries");
    Check(GarageCar.ParseDial("")==null,"Dial-in is optional");
    Throws<ArgumentException>(()=>GarageCar.ParseDial("0.0001"),"Reject fractional milliseconds");
    Throws<InvalidOperationException>(()=>store.SaveCar(bob.Id,null,"blue camaro","Drag","",null),"Duplicate garage name rejected");
    Throws<ArgumentException>(()=>store.SaveCar(bob.Id,null,"Invalid","","",null),"Require discipline");
    Throws<ArgumentException>(()=>store.SaveCar(bob.Id,null,"Invalid","Circuit","",1000),"Circuit has no default dial");
    Throws<ArgumentException>(()=>store.SaveCar(bob.Id,null,"Invalid","Drag","",99),"Enforce Drag minimum dial");
    Throws<ArgumentException>(()=>store.SaveCar(bob.Id,null,"Invalid","Drag","",60001),"Enforce Drag maximum dial");
    var roadCar=store.SaveCar(alice.Id,null,"GT","Circuit","GT",null);
    Throws<InvalidOperationException>(()=>store.RegisterCars(day.Id,[circuit.Id,drag.Id],alice.Id,[roadCar.Id]),"Reject mixed-discipline car entry");
    Check(store.Cars(day.Id,circuit.Id,alice.Id)=="" && store.Roster(day.Id).Count==3,"Rollback incompatible entry and attendance");
    var red=store.SaveCar(alice.Id,null,"Red","Drag","",null);
    var white=store.SaveCar(alice.Id,null,"White","Drag","",null);
    Throws<InvalidOperationException>(()=>store.RegisterCars(day.Id,[drag.Id],alice.Id,[red.Id,blue.Id]),"Other racers' cars refused");
    Check(store.Cars(day.Id,drag.Id,alice.Id)=="","Failed batch rolls back all car entries");
    Check(store.RegisterCars(day.Id,[drag.Id],alice.Id,[red.Id,white.Id,red.Id]).Entries==2 &&
        store.RegisterCars(day.Id,[drag.Id],alice.Id,[white.Id,red.Id]).Entries==0 &&
        store.Roster(day.Id).Count==3,"One attendance row, two cars, no duplicates");
    var entriesCsv=store.DragEntriesCsv(day);
    Check(entriesCsv.Split(Environment.NewLine,StringSplitOptions.RemoveEmptyEntries).Length==5 &&
        entriesCsv.Contains(blue.Id.ToString()) && entriesCsv.Contains("1250") && !entriesCsv.Contains("private@example"),
        "Drag export includes each car and optional default without contact details");
    Throws<ArgumentException>(()=>store.ExportRoster(day,dbPath),"Prevent export over open database");
    var input=dbPath+".json";
    try
    {
        const string data="""
            {"schemaVersion":5,"race":{"raceName":"Test","createdLocal":"2026-12-29T12:34:56","racers":[{"racerName":"A","totalLaps":3}],"laps":[{"racerName":"A","fastestLapEligible":true,"lapMilliseconds":1500},{"racerName":"A","fastestLapEligible":false,"lapMilliseconds":500},{"racerName":"A","fastestLapEligible":true,"lapMilliseconds":null}]}}
            """;
        File.WriteAllText(input,data);
        var race=Archive.Read(input,"bench");
        var mapping=new Dictionary<string,Guid>{{"A",alice.Id}};
        Throws<InvalidOperationException>(()=>store.Import(race,drag.Id,mapping,true),"Wrong discipline rolls back");
        Check(store.Import(race,circuit.Id,mapping,true) && !store.Import(race,circuit.Id,mapping,true),"Duplicate import is a no-op");
        Check(store.Report("Personal bests",alice.Id).Rows[0]["BestLapMs"].ToString()=="1500","Ignore untimed and ineligible laps");
        File.WriteAllText(input,data.Replace("1500","1600"));
        Throws<InvalidOperationException>(()=>store.Import(Archive.Read(input,"bench"),circuit.Id,mapping,true),"Changed race requires review");
        Check(store.Report("Race history").Rows.Count==1 && store.Report("Attendance").Rows.Count==2,"Results do not register attendance");
        File.WriteAllText(input,data.Replace("Version\":5","Version\":6"));
        Throws<InvalidDataException>(()=>Archive.Read(input,"bench"),"Unknown archive version rejected");
    }
    finally { File.Delete(input); }
    var earlierRoster=store.RosterCsv(day);
    var earlierEntries=store.DragEntriesCsv(day);
    Throws<InvalidOperationException>(()=>store.SetCarRetired(alice.Id,blue.Id,true),"Only owner can retire car");
    store.SetCarRetired(bob.Id,blue.Id,true);
    Check(!reopened.Garage(bob.Id).Any(c=>c.Id==blue.Id) && reopened.Garage(bob.Id,true).Single(c=>c.Id==blue.Id).RetiredUtc!=null,
        "Retirement persists and hides car by default");
    Check(store.RosterCsv(day)==earlierRoster && store.DragEntriesCsv(day)==earlierEntries,"Retirement preserves existing registrations and exports");
    Throws<InvalidOperationException>(()=>store.SaveCar(bob.Id,blue.Id,"Changed","Drag","",null),"Retired car is read-only");
    Throws<InvalidOperationException>(()=>store.RegisterCars(day.Id,[drag.Id],bob.Id,[blue.Id]),"Reject stale retired car selection");
    store.SetCarRetired(bob.Id,blue.Id,false);
    Check(store.Garage(bob.Id).Contains(revised),"Restoring preserves ID, class and dial");
    Check(store.DirectorMinutes()==0 && !store.Unlock("0000"),"No default PIN");
    Throws<ArgumentException>(()=>store.SetPin("abc",5),"Invalid PIN rejected");
    store.SetPin("482791",5);
    Check(!store.Unlock("3333") && reopened.Unlock("482791"),"Shared PIN checked after reopening");
    store.SetPin("9432",3,"482791");
    Check(!store.Unlock("482791") && reopened.Unlock("9432") && store.DirectorMinutes()==3,"PIN rotation and idle preference");
    var tempClass=store.SaveCategory(null,"Tyop","Circuit");
    store.SaveCategory(tempClass,"Temporary","Circuit");
    Check(store.Library().Any(c=>c.Name=="Temporary"),"Correct typo");
    store.ManageCategory(tempClass,"Delete");
    var category=store.SaveCategory(null,"Touring","Circuit");
    store.ManageCategory(category,"Retire");
    var meet=new DateOnly(2027,1,1);
    Throws<InvalidOperationException>(()=>store.CreateEvent("Hidden",meet,"A","Long",[category]),"Retired class blocked");
    store.ManageCategory(category,"Restore");
    var firstDay=store.CreateEvent("Morning",meet,"A","Long",[category]);
    var secondDay=store.CreateEvent("Noon",meet,"B","Short",[category]);
    var thirdDay=store.CreateEvent("Final",meet,"A","Long",[category]);
    Throws<InvalidOperationException>(()=>store.ManageCategory(category,"Delete"),"Used category protected");
    var schedule=store.Schedule(firstDay.Date,alice.Id);
    Check(schedule.Count==3 && schedule.Select(r=>r.Track).SequenceEqual(new[]{"A","B","A"}),"Three races on two tracks");
    var requests=schedule.Select(r=>new EntryChange(r.EventId,r.ClassId,true)).ToArray();
    var fob=CredentialKey.Rfid("05060708");
    Throws<InvalidOperationException>(()=>store.ChangeEntries(bob.Id,requests,false,fob),"Wrong fob cannot register");
    store.SetStatus(requests[1].ClassId,"Closed");
    Throws<InvalidOperationException>(()=>store.ChangeEntries(alice.Id,requests,false,fob),"Closed race rejects whole batch");
    Throws<InvalidOperationException>(()=>store.ChangeEntries(alice.Id,requests,RegistrationMode.Staffed),"Staff cannot override closed races");
    Throws<InvalidOperationException>(()=>store.ChangeEntries(bob.Id,[requests[0]],RegistrationMode.Staffed,fob),"Staff scan ownership rechecked");
    Check(store.Roster(firstDay.Id).Count==0,"No partial sign-up");
    store.ChangeEntries(bob.Id,[requests[0]],RegistrationMode.Staffed);
    Check(store.ChangeEntries(bob.Id,[requests[0] with { Enter=false }],RegistrationMode.Staffed)==1,"Staff can withdraw open entries");

    store.ChangeEntries(alice.Id,requests,true);
    Check(store.Schedule(firstDay.Date,alice.Id).All(r=>r.Count==1 && r.Entered),"Director override and counts");
    store.SetStatus(requests[0].ClassId,"Completed");
    Throws<InvalidOperationException>(()=>store.Unregister(firstDay.Id,requests[0].ClassId,alice.Id),"Completed race protected");
    Throws<InvalidOperationException>(()=>store.SetStatus(requests[0].ClassId,"Open"),"Completion is final");
    store.SetStatus(requests[1].ClassId,"In progress");
    Throws<InvalidOperationException>(()=>store.ChangeEntries(alice.Id,[requests[1] with { Enter=false }],RegistrationMode.Staffed),"Staff cannot withdraw during race");
    Throws<InvalidOperationException>(()=>store.Register(secondDay.Id,requests[1].ClassId,bob.Id),"No new entries during race");
    Check(store.Unregister(secondDay.Id,requests[1].ClassId,alice.Id),"Director can withdraw during race");
    var exitRace=requests[2] with { Enter=false };
    Check(store.ChangeEntries(alice.Id,[exitRace],false,fob)==1 && store.Roster(thirdDay.Id).Count==0,"Withdraw own open entry");
    Check(store.ChangeEntries(alice.Id,[requests[2]],false,fob)==1 && store.ChangeEntries(alice.Id,[requests[2]],false,fob)==0,"Re-enter once");
    using (var audit=new SqliteConnection($"Data Source={dbPath};Pooling=False"))
    {
        audit.Open();
        using var cmd=audit.CreateCommand();
        cmd.CommandText="SELECT count(*) FROM Withdrawal WHERE ClassId=$id AND Director=0";
        cmd.Parameters.AddWithValue("$id",exitRace.ClassId.ToString());
        Check((long)cmd.ExecuteScalar()! == 1,"Withdrawal history retained after re-entry");
    }
    store.Backup(backupPath);
    var restored = new RegistrationStore(backupPath);
    Check(restored.Roster(day.Id).SequenceEqual(reopened.Roster(day.Id)) && restored.Credentials(alice.Id).SequenceEqual(reopened.Credentials(alice.Id)), "Backup preserves registration and credential history");
    Throws<InvalidOperationException>(() => store.Backup(backupPath), "Backup refuses unintended overwrite");
}
finally
{
    File.Delete(dbPath);
    using(var foreign=new SqliteConnection($"Data Source={dbPath};Pooling=False"))
    {
        foreign.Open();
        using var cmd=foreign.CreateCommand();
        cmd.CommandText="CREATE TABLE Other(Id INTEGER)";
        cmd.ExecuteNonQuery();
    }
    Throws<InvalidOperationException>(()=>new RegistrationStore(dbPath),"Refuse unrelated SQLite database");
    File.Delete(dbPath);
    File.Delete(backupPath);
}


var legacy = Path.Combine(Path.GetTempPath(), $"legacy-{Guid.NewGuid():N}.sqlite");
try
{
    using(var db = new SqliteConnection($"Data Source={legacy};Pooling=False"))
    {
        db.Open();
        using var cmd=db.CreateCommand();
        using var sql=new StreamReader(typeof(Program).Assembly.GetManifestResourceStream("Yarrs.Tests.Legacy.sql")!);
        cmd.CommandText=sql.ReadToEnd()+"""
            INSERT INTO Racer VALUES('00000000-0000-0000-0000-000000000001','Alex','','');
            INSERT INTO Credential SELECT '00000000-0000-0000-0000-000000000004',Id,'00112233','then',NULL FROM Racer;
            INSERT INTO Credential SELECT '00000000-0000-0000-0000-000000000005',Id,'11223344','then','later' FROM Racer;
            INSERT INTO RaceDay VALUES('00000000-0000-0000-0000-000000000002','Club','2026-12-29','Home');
            INSERT INTO EventClass VALUES('00000000-0000-0000-0000-000000000003','00000000-0000-0000-0000-000000000002','GT','Circuit');
            INSERT INTO Registration SELECT EventId,Id,'00000000-0000-0000-0000-000000000001','now' FROM EventClass;
            """;
        cmd.ExecuteNonQuery();
    }
    var migrated=new RegistrationStore(legacy);
    var raceDay=migrated.Events().Single();
    Check(raceDay.Configuration=="Standard" && migrated.Roster(raceDay.Id).Single().Name=="Alex","Upgrade preserves existing registrations");
    var owner=migrated.FindRacerByUid("00112233")!;
    Check(migrated.Credentials(owner.Id).Single(c => c.RevokedUtc=="later").Id == Guid.Parse("00000000-0000-0000-0000-000000000005")
        && migrated.FindRacerByUid("11223344")==null, "Migration retains active and revoked RFID history");
    var copy=Directory.GetFiles(Path.GetDirectoryName(legacy)!,Path.GetFileName(legacy)+".before-v7-*.sqlite").Single();
    using var backup=new SqliteConnection($"Data Source={copy};Pooling=False");
    backup.Open();
    using var version=backup.CreateCommand();
    version.CommandText="PRAGMA user_version";
    Check((long)version.ExecuteScalar()! == 1,"Pre-upgrade backup remains v1");

    // Recreate the previous credential layout with the v2 event tables intact.
    var history = migrated.Credentials(owner.Id);
    using (var db = new SqliteConnection($"Data Source={legacy};Pooling=False"))
    {
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            ALTER TABLE Car DROP COLUMN RetiredUtc; ALTER TABLE Car DROP COLUMN Discipline;
            ALTER TABLE Car DROP COLUMN PreferredClass;
            ALTER TABLE Car DROP COLUMN DefaultDialMs;
            DROP INDEX ActiveCredentialKey;
            ALTER TABLE Credential DROP COLUMN Kind;
            ALTER TABLE Credential DROP COLUMN Scope;
            ALTER TABLE Credential RENAME COLUMN Identifier TO Uid;
            CREATE UNIQUE INDEX ActiveCredentialUid ON Credential(Uid) WHERE RevokedUtc IS NULL;
            PRAGMA user_version=2;
            """;
        cmd.ExecuteNonQuery();
    }
    var upgraded = new RegistrationStore(legacy);
    Check(upgraded.Credentials(owner.Id).SequenceEqual(history) && upgraded.FindRacerByUid("00112233") == owner &&
        upgraded.Roster(raceDay.Id).Single().Name == "Alex", "Version 2 upgrade retains credentials and roster");
    var copy2 = Directory.GetFiles(Path.GetDirectoryName(legacy)!,Path.GetFileName(legacy)+".before-v7-*.sqlite").Single(p => p != copy);
    using var backup2 = new SqliteConnection($"Data Source={copy2};Pooling=False");
    backup2.Open();
    using var version2 = backup2.CreateCommand();
    version2.CommandText = "PRAGMA user_version";
    Check((long)version2.ExecuteScalar()! == 2, "Pre-upgrade backup remains v2");

    var oldClass=upgraded.Classes(raceDay.Id).Single();
    var legacyCar=upgraded.SaveCar(owner.Id,null,"Old car","Circuit","",null);
    upgraded.RegisterCars(raceDay.Id,[oldClass.Id],owner.Id,[legacyCar.Id]);
    var oldCar=upgraded.Garage(owner.Id).Single();
    using (var db = new SqliteConnection($"Data Source={legacy};Pooling=False"))
    {
        db.Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="""
            ALTER TABLE Car DROP COLUMN RetiredUtc; ALTER TABLE Car DROP COLUMN Discipline;
            ALTER TABLE Car DROP COLUMN PreferredClass;
            ALTER TABLE Car DROP COLUMN DefaultDialMs;
            PRAGMA user_version=3;
            """;
        cmd.ExecuteNonQuery();
    }
    var withGarage=new RegistrationStore(legacy);
    Check(withGarage.Garage(owner.Id).Single()==(oldCar with {Discipline=null}) && withGarage.Roster(raceDay.Id).Single().Cars=="Old car"
        && Directory.GetFiles(Path.GetDirectoryName(legacy)!,Path.GetFileName(legacy)+".before-v7-*.sqlite").Length==3,
        "Version 3 backup and garage upgrade preserve existing IDs and car entries");
    var oldDrag=withGarage.SaveCar(owner.Id,null,"Drag car","Drag","Bracket",1250);
    using (var db = new SqliteConnection($"Data Source={legacy};Pooling=False"))
    {
        db.Open();
        using var cmd=db.CreateCommand();
        cmd.CommandText="ALTER TABLE Car DROP COLUMN RetiredUtc; ALTER TABLE Car DROP COLUMN Discipline; PRAGMA user_version=4;";
        cmd.ExecuteNonQuery();
    }
    var v5=new RegistrationStore(legacy);
    Check(v5.Garage(owner.Id).Contains(oldDrag with {Discipline=null}) && v5.Roster(raceDay.Id).Single().Cars=="Old car",
        "Version 4 cars keep dial and history without guessing discipline");
    Throws<InvalidOperationException>(()=>v5.RegisterCars(raceDay.Id,[oldClass.Id],owner.Id,[oldDrag.Id]),"Unclassified car needs review");
    v5.SaveCar(owner.Id,oldCar.Id,oldCar.Name,"Circuit","",null);
    Check(v5.RegisterCars(raceDay.Id,[oldClass.Id],owner.Id,[oldCar.Id]).Entries==0,"Classifying existing car keeps the original entry");
}
finally
{
    File.Delete(legacy);
    foreach(var file in Directory.GetFiles(Path.GetDirectoryName(legacy)!,Path.GetFileName(legacy)+".before-v7-*.sqlite")) File.Delete(file);
}
Console.WriteLine($"{passed} checks passed.");
