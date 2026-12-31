using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
using Yarrs.Core;

namespace Yarrs.Storage;

// Stored in Withdrawal.Director. Values 0 and 1 keep their original meaning.
public enum RegistrationMode { SelfService = 0, Director = 1, Staffed = 2 }

public record EntryChange(Guid EventId, Guid ClassId, bool Enter, Guid? CarId = null);
public record RaceSlot(Guid EventId, Guid ClassId, string Event, string Track, string Layout,
    string Class, string Discipline, string Status, int Count, bool Entered)
{
    public string Label => $"{Event} / {Track} ({Layout}) / {Class} ({Discipline})";
}
public record LibraryClass(string Id, string Name, string Discipline, bool Retired)
{
    public override string ToString() => $"{Name} ({Discipline}){(Retired ? " - retired" : "")}";
}

public sealed partial class RegistrationStore
{
    private static void MigrateDesk(SqliteConnection db, SqliteTransaction tx)
    {
        using var cmd = Command(db, tx, """
            CREATE TABLE IF NOT EXISTS Director(Id INTEGER PRIMARY KEY CHECK(Id=1), Salt BLOB NOT NULL, Digest BLOB NOT NULL,
                Minutes INTEGER NOT NULL DEFAULT 5, Failures INTEGER NOT NULL DEFAULT 0, Retry INTEGER NOT NULL DEFAULT 0);
            CREATE TABLE IF NOT EXISTS RaceState(ClassId TEXT PRIMARY KEY REFERENCES EventClass ON DELETE CASCADE,
                Status TEXT NOT NULL CHECK(Status IN ('Open','Closed','In progress','Completed')));
            CREATE TABLE IF NOT EXISTS RetiredClass(CategoryId TEXT PRIMARY KEY REFERENCES Category ON DELETE CASCADE);
            CREATE TABLE IF NOT EXISTS Withdrawal(ClassId TEXT NOT NULL REFERENCES EventClass, RacerId TEXT NOT NULL REFERENCES Racer,
                RegisteredUtc TEXT NOT NULL, WithdrawnUtc TEXT NOT NULL, Director INTEGER NOT NULL, Cars TEXT);
            PRAGMA user_version=7;
            """);
        cmd.ExecuteNonQuery();
    }

    public int DirectorMinutes()
    {
        using var db = Open();
        using var cmd = Command(db,null,"SELECT Minutes FROM Director");
        return Convert.ToInt32(cmd.ExecuteScalar());
    }

    public void SetPin(string pin, int minutes, string? current = null)
    {
        if (pin.Length is < 4 or > 12 || !pin.All(char.IsAsciiDigit)) throw new ArgumentException("Enter 4 to 12 digits.");
        if (minutes is < 1 or > 60) throw new ArgumentException("Choose 1 to 60 minutes.");
        using var db = Open();
        using var tx = db.BeginTransaction();
        if (current != null && !Verify(db, tx, current)) throw new InvalidOperationException("Check the current PIN.");
        var salt = RandomNumberGenerator.GetBytes(16);
        using var cmd = Command(db, tx, current == null ?
            "INSERT INTO Director(Id,Salt,Digest,Minutes) VALUES(1,$salt,$hash,$minutes)" :
            "UPDATE Director SET Salt=$salt,Digest=$hash,Minutes=$minutes,Failures=0,Retry=0 WHERE Id=1",
            ("$salt",salt),("$hash",Digest(pin,salt)),("$minutes",minutes));
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    private static byte[] Digest(string pin, byte[] salt) =>
        Rfc2898DeriveBytes.Pbkdf2(pin, salt, 600000, HashAlgorithmName.SHA256, 32);

    private static bool Verify(SqliteConnection db, SqliteTransaction tx, string pin)
    {
        using var cmd = Command(db,tx,"SELECT Salt,Digest,Retry FROM Director WHERE Id=1");
        using var row = cmd.ExecuteReader();
        if (!row.Read()) return false;
        if (row.GetInt64(2) > DateTimeOffset.UtcNow.ToUnixTimeSeconds())
            throw new InvalidOperationException("Too many attempts. Wait 30 seconds and try again.");
        return CryptographicOperations.FixedTimeEquals(Digest(pin,(byte[])row[0]),(byte[])row[1]);
    }

    public bool Unlock(string pin)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        var ok = Verify(db,tx,pin);
        using var cmd = Command(db,tx,ok ? "UPDATE Director SET Failures=0,Retry=0" :
            "UPDATE Director SET Failures=Failures+1, Retry=CASE WHEN Failures>=4 THEN unixepoch()+30 ELSE 0 END");
        cmd.ExecuteNonQuery();
        tx.Commit();
        return ok;
    }

    public List<RaceSlot> Schedule(string date, Guid? racer = null)
    {
        using var db = Open();
        using var cmd = Command(db,null,"""
            SELECT d.Id,c.Id,d.Name,d.Track,l.Name,c.Name,c.Discipline,coalesce(s.Status,'Open'),
              count(g.RacerId),count(CASE WHEN g.RacerId=$r THEN 1 END)
            FROM RaceDay d JOIN Layout l ON l.Id=d.LayoutId JOIN EventClass c ON c.EventId=d.Id
            LEFT JOIN RaceState s ON s.ClassId=c.Id LEFT JOIN Registration g ON g.ClassId=c.Id
            WHERE d.Date=$date GROUP BY c.Id ORDER BY d.rowid,c.rowid
            """,("$date",date),("$r",racer));
        using var row = cmd.ExecuteReader();
        var slots = new List<RaceSlot>();
        while (row.Read()) slots.Add(new(Id(row,0),Id(row,1),row.GetString(2),row.GetString(3),row.GetString(4),
            row.GetString(5),row.GetString(6),row.GetString(7),row.GetInt32(8),row.GetInt32(9)>0));
        return slots;
    }

    public void SetStatus(Guid id, string status)
    {
        using var db = Open();
        using var cmd = Command(db,null,"""
            INSERT INTO RaceState VALUES($id,$status) ON CONFLICT(ClassId) DO UPDATE SET Status=$status WHERE Status!='Completed'
            """,("$id",id),("$status",status));
        if (cmd.ExecuteNonQuery()!=1) throw new InvalidOperationException("Completed races are final.");
    }

    private static void CheckAccess(SqliteConnection db, SqliteTransaction tx, Guid id, bool withdraw, bool director)
    {
        using var cmd = Command(db,tx,"SELECT Status FROM RaceState WHERE ClassId=$id",("$id",id));
        string status = cmd.ExecuteScalar() as string ?? "Open";
        if (status=="Open" || director && (status=="Closed" || withdraw && status=="In progress")) return;
        throw new InvalidOperationException($"Race is {status}. Registration cannot be changed.");
    }

    public int ChangeEntries(Guid racer, IEnumerable<EntryChange> changes, bool director, CredentialKey? card = null)
    {
        return ChangeEntries(racer, changes, director ? RegistrationMode.Director : RegistrationMode.SelfService, card);
    }

    public int ChangeEntries(Guid racer, IEnumerable<EntryChange> changes, RegistrationMode mode, CredentialKey? card = null)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        bool director = mode == RegistrationMode.Director;
        using var db = Open();
        using var tx = db.BeginTransaction();
        if (mode == RegistrationMode.SelfService || card != null)
        {
            using var check = Command(db,tx,"SELECT 1 FROM Credential WHERE RacerId=$r AND Kind='rfid' AND Identifier=$uid AND RevokedUtc IS NULL",
                ("$r",racer),("$uid",card?.Identifier));
            if (card?.IsRfid != true || check.ExecuteScalar()==null) throw new InvalidOperationException("Scan your assigned fob again.");
        }
        int count = 0;
        foreach (var change in changes)
        {
            if (change.Enter)
            {
                var added = AddEntries(db,tx,change.EventId,[change.ClassId],racer,
                    change.CarId is Guid car ? [car] : [],director);
                count += added.Classes + added.Entries;
                continue;
            }
            CheckAccess(db,tx,change.ClassId,true,director);
            using var history = Command(db,tx,"""
                INSERT INTO Withdrawal SELECT ClassId,RacerId,RegisteredUtc,$now,$director,
                    (SELECT group_concat(CarId) FROM RaceEntry WHERE ClassId=$c AND RacerId=$r)
                FROM Registration WHERE EventId=$e AND ClassId=$c AND RacerId=$r
                """,("$now",Now()),("$director",(int)mode),("$e",change.EventId),("$c",change.ClassId),("$r",racer));
            history.ExecuteNonQuery();
            using var remove = Command(db,tx,"DELETE FROM Registration WHERE EventId=$e AND ClassId=$c AND RacerId=$r",
                ("$e",change.EventId),("$c",change.ClassId),("$r",racer));
            count += remove.ExecuteNonQuery();
        }
        tx.Commit();
        return count;
    }

    public List<LibraryClass> Library()
    {
        using var db = Open();
        using var cmd = Command(db,null,"SELECT c.Id,c.Name,c.Discipline,r.CategoryId FROM Category c LEFT JOIN RetiredClass r ON r.CategoryId=c.Id ORDER BY c.Name,c.Discipline");
        using var row = cmd.ExecuteReader();
        var result = new List<LibraryClass>();
        while (row.Read()) result.Add(new(row.GetString(0),row.GetString(1),row.GetString(2),!row.IsDBNull(3)));
        return result;
    }

    public string SaveCategory(string? id, string name, string discipline)
    {
        if (discipline is not ("Drag" or "Circuit")) throw new ArgumentException("Choose Drag or Circuit.");
        name = Required(name,"Class name");
        using var db = Open();
        using var tx = db.BeginTransaction();
        string key = id ?? Guid.NewGuid().ToString();
        using var cmd = Command(db,tx,id == null ?
            "INSERT INTO Category VALUES($id,$name,$kind)" :
            """
            UPDATE Category SET Name=$name WHERE Id=$id;
            UPDATE EventClass SET Name=$name WHERE CategoryId=$id;
            """,("$id",key),("$name",name),("$kind",discipline));
        cmd.ExecuteNonQuery();
        tx.Commit();
        return key;
    }

    public void ManageCategory(string id, string action)
    {
        using var db = Open();
        using var cmd = Command(db,null,action switch
        {
            "Retire" => "INSERT INTO RetiredClass VALUES($id)",
            "Restore" => "DELETE FROM RetiredClass WHERE CategoryId=$id",
            "Delete" => "DELETE FROM Category WHERE Id=$id AND NOT EXISTS(SELECT 1 FROM EventClass WHERE CategoryId=$id) AND NOT EXISTS(SELECT 1 FROM Race WHERE CategoryId=$id)",
            _ => throw new ArgumentException("Unknown action.")
        },("$id",id));
        if (cmd.ExecuteNonQuery()!=1) throw new InvalidOperationException("This class is in use. Retire it instead.");
    }

    private static void AttachClass(SqliteConnection db, SqliteTransaction tx, Guid day, string category)
    {
        using var cmd = Command(db,tx,"""
            INSERT INTO EventClass SELECT $id,$day,Name,Discipline,Id FROM Category
            WHERE Id=$category AND NOT EXISTS(SELECT 1 FROM RetiredClass WHERE CategoryId=$category)
            """,("$id",Guid.NewGuid()),("$day",day),("$category",category));
        if (cmd.ExecuteNonQuery()!=1) throw new InvalidOperationException("Choose an active class.");
    }

    public void AddClasses(Guid day, IEnumerable<string> categories)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        foreach (var id in categories) AttachClass(db,tx,day,id);
        tx.Commit();
    }

    public void RemoveUnusedClass(Guid id)
    {
        using var db = Open();
        using var cmd = Command(db,null,"""
            DELETE FROM EventClass WHERE Id=$id AND NOT EXISTS(SELECT 1 FROM Registration WHERE ClassId=$id)
            AND NOT EXISTS(SELECT 1 FROM Withdrawal WHERE ClassId=$id)
            AND NOT EXISTS(SELECT 1 FROM RaceState WHERE ClassId=$id AND Status IN ('In progress','Completed'))
            """,("$id",id));
        if (cmd.ExecuteNonQuery()!=1) throw new InvalidOperationException("This race has started or has registration history.");
    }
}
