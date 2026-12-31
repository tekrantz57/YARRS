using Microsoft.Data.Sqlite;

namespace Yarrs.Storage;

public sealed partial class RegistrationStore
{
    private const long ApplicationId = 0x59415252; // YARR

    private void ValidateAndBackUp(SqliteConnection db)
    {
        long Number(string sql)
        {
            using var cmd = Command(db, null, sql);
            return (long)cmd.ExecuteScalar()!;
        }
        long id = Number("PRAGMA application_id;"), version = Number("PRAGMA user_version;");
        var tables = new Dictionary<string,string>();
        using (var cmd = Command(db, null, "SELECT name,sql FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'"))
        using (var row = cmd.ExecuteReader())
            while (row.Read()) tables.Add(row.GetString(0),row.GetString(1));
        if (version == 0 && id == 0 && Number("SELECT count(*) FROM sqlite_master") == 0) return;
        if (version is not (1 or 2 or 3 or 4 or 5 or 6 or 7) || id != (version == 1 ? 0 : ApplicationId))
            throw new InvalidOperationException("Unrecognized database or unsupported YARRS version. No changes made.");
        string index = version < 3 ? "ActiveCredentialUid" : "ActiveCredentialKey";
        string columns = version < 3 ? "c.Uid" : "c.Kind,c.Scope,c.Identifier";
        string[] expected = ["Racer","Credential","RaceDay","EventClass","Registration"];
        if (!expected.All(tables.ContainsKey) || (version == 1 && tables.Count != 5) ||
            Number($"SELECT count(*) FROM sqlite_master WHERE type='index' AND name='{index}' AND tbl_name='Credential'") != 1)
            throw new InvalidOperationException("This database does not match YARRS.");
        using var shape = Command(db,null,$"""
            SELECT r.Id,r.Name,r.Nickname,r.Contact,c.Id,{columns},c.RacerId,c.ActivatedUtc,c.RevokedUtc,
                   d.Id,d.Name,d.Date,d.Track,e.Id,e.EventId,e.Name,e.Discipline,g.EventId,g.ClassId,g.RacerId,g.RegisteredUtc
            FROM Racer r, Credential c, RaceDay d, EventClass e, Registration g LIMIT 0;
            """);
        shape.ExecuteNonQuery();
        if (version == 7) return;
        using var integrity = Command(db,null,"PRAGMA quick_check;");
        if ((string?)integrity.ExecuteScalar() != "ok" || Number("SELECT count(*) FROM pragma_foreign_key_check") != 0)
            throw new InvalidOperationException("Database integrity check failed. Restore a verified backup.");
        Backup(DatabasePath + ".before-v7-" + Guid.NewGuid().ToString("N") + ".sqlite");
    }

    private static void MigrateCredentials(SqliteConnection db, SqliteTransaction tx)
    {
        using var cmd = Command(db, tx, """
            DROP INDEX ActiveCredentialUid;
            ALTER TABLE Credential RENAME COLUMN Uid TO Identifier;
            ALTER TABLE Credential ADD COLUMN Kind TEXT NOT NULL DEFAULT 'rfid';
            ALTER TABLE Credential ADD COLUMN Scope TEXT NOT NULL DEFAULT 'global';
            CREATE UNIQUE INDEX ActiveCredentialKey ON Credential(Kind,Scope,Identifier) WHERE RevokedUtc IS NULL;
            PRAGMA user_version=3;
            """);
        cmd.ExecuteNonQuery();
    }

    private static void Migrate(SqliteConnection db, SqliteTransaction tx)
    {
        using var cmd = Command(db,tx,$"""
            CREATE TABLE Track(Id TEXT PRIMARY KEY, Name TEXT NOT NULL COLLATE NOCASE UNIQUE);
            CREATE TABLE Layout(Id TEXT PRIMARY KEY, TrackId TEXT NOT NULL REFERENCES Track, Name TEXT NOT NULL COLLATE NOCASE, UNIQUE(TrackId,Name));
            CREATE TABLE Category(Id TEXT PRIMARY KEY, Name TEXT NOT NULL COLLATE NOCASE, Discipline TEXT NOT NULL, UNIQUE(Name,Discipline));
            ALTER TABLE RaceDay ADD COLUMN LayoutId TEXT REFERENCES Layout;
            ALTER TABLE EventClass ADD COLUMN CategoryId TEXT REFERENCES Category;
            INSERT INTO Track SELECT lower(hex(randomblob(16))),Track FROM RaceDay GROUP BY Track COLLATE NOCASE;
            INSERT INTO Layout SELECT lower(hex(randomblob(16))),Id,'Standard' FROM Track;
            UPDATE RaceDay SET LayoutId=(SELECT l.Id FROM Layout l JOIN Track t ON t.Id=l.TrackId WHERE t.Name=RaceDay.Track);
            INSERT INTO Category SELECT lower(hex(randomblob(16))),Name,Discipline FROM EventClass GROUP BY Name,Discipline;
            UPDATE EventClass SET CategoryId=(SELECT Id FROM Category WHERE Category.Name=EventClass.Name AND Category.Discipline=EventClass.Discipline);
            CREATE TABLE Car(Id TEXT PRIMARY KEY, RacerId TEXT NOT NULL REFERENCES Racer, Name TEXT NOT NULL COLLATE NOCASE, UNIQUE(RacerId,Name), UNIQUE(Id,RacerId));
            CREATE TABLE RaceEntry(EventId TEXT, ClassId TEXT, RacerId TEXT, CarId TEXT, PRIMARY KEY(EventId,ClassId,RacerId,CarId),
                FOREIGN KEY(EventId,ClassId,RacerId) REFERENCES Registration ON DELETE CASCADE, FOREIGN KEY(CarId,RacerId) REFERENCES Car(Id,RacerId));
            CREATE TABLE Race(Id TEXT PRIMARY KEY, SourceKey TEXT UNIQUE, Hash TEXT UNIQUE, PayloadHash TEXT, Source TEXT, Title TEXT, Stamp TEXT,
                LayoutId TEXT NOT NULL REFERENCES Layout, CategoryId TEXT NOT NULL REFERENCES Category, Format TEXT, Official INTEGER, Archive BLOB, ImportedUtc TEXT);
            CREATE TABLE RaceResult(RaceId TEXT REFERENCES Race, RacerId TEXT REFERENCES Racer, Alias TEXT, CarName TEXT, Place INTEGER,
                Laps INTEGER, BestMs INTEGER, ReactionUs INTEGER, ElapsedUs INTEGER, SpeedX100 INTEGER, Samples INTEGER, SigmaMs REAL);
            CREATE INDEX RacerResults ON RaceResult(RacerId,RaceId);
            CREATE TABLE SourceAlias(Source TEXT, ExternalKey TEXT, RacerId TEXT REFERENCES Racer, PRIMARY KEY(Source,ExternalKey));
            PRAGMA application_id={ApplicationId};
            PRAGMA user_version=2;
            """);
        cmd.ExecuteNonQuery();
    }

    private static void SaveDay(SqliteConnection db, SqliteTransaction tx, RaceDay day, string layout)
    {
        using var cmd = Command(db,tx,"""
            INSERT INTO Track VALUES($trackId,$track) ON CONFLICT(Name) DO NOTHING;
            INSERT INTO Layout SELECT $layout,Id,$config FROM Track WHERE Name=$track ON CONFLICT(TrackId,Name) DO NOTHING;
            INSERT INTO RaceDay SELECT $id,$name,$date,$track,l.Id FROM Layout l JOIN Track t ON l.TrackId=t.Id WHERE t.Name=$track AND l.Name=$config;
            """, ("$trackId", Guid.NewGuid()), ("$layout", Guid.NewGuid()), ("$config",layout), ("$id",day.Id), ("$name",day.Name), ("$date",day.Date), ("$track",day.Track));
        cmd.ExecuteNonQuery();
    }

    private static void SaveClass(SqliteConnection db, EventClass item)
    {
        using var tx = db.BeginTransaction();
        using var cmd = Command(db,tx,"""
            INSERT INTO Category VALUES($category,$name,$discipline) ON CONFLICT(Name,Discipline) DO NOTHING;
            INSERT INTO EventClass SELECT $id,$event,$name,$discipline,Id FROM Category WHERE Name=$name AND Discipline=$discipline;
            """, ("$category",Guid.NewGuid()), ("$id",item.Id), ("$event",item.EventId), ("$name",item.Name), ("$discipline",item.Discipline));
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    public int RegisterMany(Guid eventId, IEnumerable<Guid> classIds, Guid racerId)
        => RegisterCars(eventId,classIds,racerId,[]).Classes;

    public (int Classes,int Entries) RegisterCars(Guid eventId, IEnumerable<Guid> classIds, Guid racerId, IEnumerable<Guid> carIds, bool overrideClosed = false)
    {
        var cars = carIds.Distinct().ToArray();
        var ids = classIds.Distinct().ToArray();
        if (ids.Length == 0) throw new ArgumentException("Choose at least one class.");
        using var db = Open();
        using var tx = db.BeginTransaction();
        var counts = AddEntries(db, tx, eventId, ids, racerId, cars, overrideClosed);
        tx.Commit();
        return counts;
    }

    private static (int Classes,int Entries) AddEntries(SqliteConnection db, SqliteTransaction tx, Guid eventId,
        Guid[] ids, Guid racerId, Guid[] cars, bool overrideClosed)
    {
        int added = 0, entries = 0;
        foreach (var id in ids)
        {
            CheckAccess(db, tx, id, false, overrideClosed);
            using var insert = Command(db, tx, "INSERT INTO Registration VALUES($day,$class,$racer,$now) ON CONFLICT(EventId,ClassId,RacerId) DO NOTHING",
                ("$day",eventId), ("$class",id), ("$racer",racerId), ("$now",Now()));
            added += insert.ExecuteNonQuery();
            foreach (var carId in cars)
            {
                using var match = Command(db,tx,"""
                    SELECT 1 FROM Car a JOIN EventClass c ON c.Discipline=a.Discipline
                    WHERE a.Id=$car AND a.RacerId=$racer AND a.RetiredUtc IS NULL AND c.Id=$class AND c.EventId=$day
                    """, ("$day",eventId), ("$class",id), ("$racer",racerId), ("$car",carId));
                if (match.ExecuteScalar()==null)
                    throw new InvalidOperationException("Select this racer's active cars for the checked discipline. Enter Drag and Circuit cars separately.");
                using var add = Command(db,tx,"""
                    INSERT INTO RaceEntry(EventId,ClassId,RacerId,CarId) VALUES($day,$class,$racer,$car)
                    ON CONFLICT(EventId,ClassId,RacerId,CarId) DO NOTHING;
                    """, ("$day",eventId), ("$class",id), ("$racer",racerId), ("$car",carId));
                entries += add.ExecuteNonQuery();
            }
        }
        return (added,entries);
    }

    public string Cars(Guid day, Guid category, Guid racer)
    {
        using var db = Open();
        using var cmd = Command(db,null,"SELECT group_concat(c.Name, ', ') FROM Car c JOIN RaceEntry e ON c.Id=e.CarId WHERE e.EventId=$day AND e.ClassId=$class AND e.RacerId=$racer",("$day",day),("$class",category),("$racer",racer));
        return cmd.ExecuteScalar() as string ?? "";
    }
}
