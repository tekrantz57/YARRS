using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Yarrs.Core;

namespace Yarrs.Storage;

public sealed record Racer(Guid Id, string Name, string Nickname, string Contact)
{
    public override string ToString() => string.IsNullOrEmpty(Nickname) ? Name : $"{Name} ({Nickname})";
}
public sealed record Credential(Guid Id, Guid RacerId, string Uid, string ActivatedUtc, string? RevokedUtc)
{
    public override string ToString() => $"{Uid} — {(RevokedUtc == null ? "Active" : "Revoked")}";
}
public sealed record RaceDay(Guid Id, string Name, string Date, string Track)
{
    public override string ToString() => $"{Date} — {Name} ({Track})";
}
public sealed record EventClass(Guid Id, Guid EventId, string Name, string Discipline)
{
    public override string ToString() => $"{Name} ({Discipline})";
}
public sealed record RosterEntry(Guid RacerId, string Name, string Nickname, Guid ClassId,
    string ClassName, string Discipline, string RegisteredUtc);

public sealed class RegistrationStore
{
    private readonly string _connectionString;
    public string DatabasePath { get; }

    public RegistrationStore(string databasePath)
    {
        DatabasePath = Path.GetFullPath(databasePath);
        Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath, ForeignKeys = true, Pooling = false, DefaultTimeout = 5
        }.ToString();
        using var db = Open();
        using var transaction = db.BeginTransaction();
        using var version = Command(db, transaction, "PRAGMA user_version;");
        long schema = (long)version.ExecuteScalar()!;
        if (schema == 0)
        {
            using var cmd = Command(db, transaction, """
                CREATE TABLE Racer (Id TEXT PRIMARY KEY NOT NULL, Name TEXT NOT NULL CHECK(length(trim(Name)) > 0), Nickname TEXT NOT NULL, Contact TEXT NOT NULL);
                CREATE TABLE Credential (Id TEXT PRIMARY KEY NOT NULL, RacerId TEXT NOT NULL REFERENCES Racer(Id), Uid TEXT NOT NULL, ActivatedUtc TEXT NOT NULL, RevokedUtc TEXT);
                CREATE UNIQUE INDEX ActiveCredentialUid ON Credential(Uid) WHERE RevokedUtc IS NULL;
                CREATE TABLE RaceDay (Id TEXT PRIMARY KEY NOT NULL, Name TEXT NOT NULL, Date TEXT NOT NULL, Track TEXT NOT NULL);
                CREATE TABLE EventClass (Id TEXT PRIMARY KEY NOT NULL, EventId TEXT NOT NULL REFERENCES RaceDay(Id), Name TEXT NOT NULL COLLATE NOCASE, Discipline TEXT NOT NULL CHECK(Discipline IN ('Drag','Circuit')), UNIQUE(EventId, Name, Discipline), UNIQUE(Id, EventId));
                CREATE TABLE Registration (EventId TEXT NOT NULL, ClassId TEXT NOT NULL, RacerId TEXT NOT NULL REFERENCES Racer(Id), RegisteredUtc TEXT NOT NULL,
                    PRIMARY KEY(EventId, ClassId, RacerId), FOREIGN KEY(ClassId, EventId) REFERENCES EventClass(Id, EventId));
                PRAGMA user_version = 1;
                """);
            cmd.ExecuteNonQuery();
        }
        else if (schema != 1) throw new InvalidOperationException($"Unsupported database schema {schema}.");
        transaction.Commit();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connectionString);
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }

    private static SqliteCommand Command(SqliteConnection db, SqliteTransaction? tx, string sql, params (string Key, object? Value)[] args)
    {
        var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (key, value) in args) cmd.Parameters.AddWithValue(key, value is Guid id ? id.ToString("D") : value ?? DBNull.Value);
        return cmd;
    }

    private static string Required(string value, string label)
    {
        value = value.Trim();
        if (value.Length == 0) throw new ArgumentException($"{label} is required.");
        return value;
    }
    private static string Uid(string value)
    {
        var parsed = ReaderProtocol.Parse("TAG " + value.Trim());
        return parsed.Kind == ReaderMessageKind.Tag ? parsed.Value : throw new ArgumentException("Enter a valid 4, 7 or 10 byte hexadecimal UID.");
    }
    private static string Now() => DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
    private static Guid Id(SqliteDataReader row, int column) => Guid.Parse(row.GetString(column));

    public Racer SaveRacer(Guid? id, string name, string nickname, string contact)
    {
        var racer = new Racer(id ?? Guid.NewGuid(), Required(name, "Name"), nickname.Trim(), contact.Trim());
        using var db = Open();
        using var cmd = Command(db, null, id.HasValue
            ? "UPDATE Racer SET Name=$name, Nickname=$nick, Contact=$contact WHERE Id=$id;"
            : "INSERT INTO Racer(Id,Name,Nickname,Contact) VALUES($id,$name,$nick,$contact);",
            ("$id", racer.Id), ("$name", racer.Name), ("$nick", racer.Nickname), ("$contact", racer.Contact));
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Racer no longer exists.");
        return racer;
    }

    private static Racer ReadRacer(SqliteDataReader row) => new(Id(row, 0), row.GetString(1), row.GetString(2), row.GetString(3));

    public List<Racer> Racers()
    {
        using var db = Open();
        using var cmd = Command(db, null, "SELECT Id,Name,Nickname,Contact FROM Racer ORDER BY Name COLLATE NOCASE, Id;");
        using var row = cmd.ExecuteReader();
        var result = new List<Racer>();
        while (row.Read()) result.Add(ReadRacer(row));
        return result;
    }

    public Racer? FindRacerByUid(string uid)
    {
        using var db = Open();
        using var cmd = Command(db, null, "SELECT r.Id,r.Name,r.Nickname,r.Contact FROM Racer r JOIN Credential c ON c.RacerId=r.Id WHERE c.Uid=$uid AND c.RevokedUtc IS NULL;", ("$uid", Uid(uid)));
        using var row = cmd.ExecuteReader();
        return row.Read() ? ReadRacer(row) : null;
    }

    public List<Credential> Credentials(Guid racerId)
    {
        using var db = Open();
        using var cmd = Command(db, null, "SELECT Id,RacerId,Uid,ActivatedUtc,RevokedUtc FROM Credential WHERE RacerId=$racer ORDER BY RevokedUtc IS NOT NULL, ActivatedUtc, Id;", ("$racer", racerId));
        using var row = cmd.ExecuteReader();
        var result = new List<Credential>();
        while (row.Read()) result.Add(new(Id(row, 0), Id(row, 1), row.GetString(2), row.GetString(3), row.IsDBNull(4) ? null : row.GetString(4)));
        return result;
    }

    // The old card is revoked only if the new assignment succeeds, atomically.
    public void AssignCredential(Guid racerId, string uid, Guid? replaceCredentialId = null)
    {
        uid = Uid(uid);
        using var db = Open();
        using var tx = db.BeginTransaction();
        using (var active = Command(db, tx, "SELECT Id FROM Credential WHERE Uid=$uid AND RevokedUtc IS NULL;", ("$uid", uid)))
            if (active.ExecuteScalar() != null) throw new InvalidOperationException("That RFID credential is already assigned. Revoke it explicitly before reassignment.");
        string now = Now();
        if (replaceCredentialId.HasValue)
        {
            using var revoke = Command(db, tx, "UPDATE Credential SET RevokedUtc=$now WHERE Id=$id AND RacerId=$racer AND RevokedUtc IS NULL;", ("$now", now), ("$id", replaceCredentialId.Value), ("$racer", racerId));
            if (revoke.ExecuteNonQuery() != 1) throw new InvalidOperationException("The selected active credential no longer exists.");
        }
        using var cmd = Command(db, tx, "INSERT INTO Credential(Id,RacerId,Uid,ActivatedUtc) VALUES($id,$racer,$uid,$now);", ("$id", Guid.NewGuid()), ("$racer", racerId), ("$uid", uid), ("$now", now));
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    public void RevokeCredential(Guid racerId, Guid credentialId)
    {
        using var db = Open();
        using var cmd = Command(db, null, "UPDATE Credential SET RevokedUtc=$now WHERE Id=$id AND RacerId=$racer AND RevokedUtc IS NULL;", ("$now", Now()), ("$id", credentialId), ("$racer", racerId));
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("The selected active credential no longer exists.");
    }

    public RaceDay CreateEvent(string name, DateOnly date, string track)
    {
        var day = new RaceDay(Guid.NewGuid(), Required(name, "Event name"), date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Required(track, "Track"));
        using var db = Open();
        using var cmd = Command(db, null, "INSERT INTO RaceDay(Id,Name,Date,Track) VALUES($id,$name,$date,$track);", ("$id", day.Id), ("$name", day.Name), ("$date", day.Date), ("$track", day.Track));
        cmd.ExecuteNonQuery();
        return day;
    }

    public List<RaceDay> Events()
    {
        using var db = Open();
        using var cmd = Command(db, null, "SELECT Id,Name,Date,Track FROM RaceDay ORDER BY Date DESC, Name, Id;");
        using var row = cmd.ExecuteReader();
        var result = new List<RaceDay>();
        while (row.Read()) result.Add(new(Id(row, 0), row.GetString(1), row.GetString(2), row.GetString(3)));
        return result;
    }

    public EventClass CreateClass(Guid eventId, string name, string discipline)
    {
        if (discipline is not ("Drag" or "Circuit")) throw new ArgumentException("Select Drag or Circuit.");
        var item = new EventClass(Guid.NewGuid(), eventId, Required(name, "Class name"), discipline);
        using var db = Open();
        using var cmd = Command(db, null, "INSERT INTO EventClass(Id,EventId,Name,Discipline) VALUES($id,$event,$name,$discipline);", ("$id", item.Id), ("$event", eventId), ("$name", item.Name), ("$discipline", discipline));
        cmd.ExecuteNonQuery();
        return item;
    }

    public List<EventClass> Classes(Guid eventId)
    {
        using var db = Open();
        using var cmd = Command(db, null, "SELECT Id,EventId,Name,Discipline FROM EventClass WHERE EventId=$event ORDER BY Discipline,Name;", ("$event", eventId));
        using var row = cmd.ExecuteReader();
        var result = new List<EventClass>();
        while (row.Read()) result.Add(new(Id(row, 0), Id(row, 1), row.GetString(2), row.GetString(3)));
        return result;
    }

    public bool Register(Guid eventId, Guid classId, Guid racerId)
    {
        using var db = Open();
        using var cmd = Command(db, null, "INSERT INTO Registration(EventId,ClassId,RacerId,RegisteredUtc) VALUES($event,$class,$racer,$now) ON CONFLICT(EventId,ClassId,RacerId) DO NOTHING;", ("$event", eventId), ("$class", classId), ("$racer", racerId), ("$now", Now()));
        return cmd.ExecuteNonQuery() == 1;
    }

    public bool Unregister(Guid eventId, Guid classId, Guid racerId)
    {
        using var db = Open();
        using var cmd = Command(db, null, "DELETE FROM Registration WHERE EventId=$event AND ClassId=$class AND RacerId=$racer;", ("$event", eventId), ("$class", classId), ("$racer", racerId));
        return cmd.ExecuteNonQuery() == 1;
    }

    public List<RosterEntry> Roster(Guid eventId)
    {
        using var db = Open();
        using var cmd = Command(db, null, """
            SELECT r.Id,r.Name,r.Nickname,c.Id,c.Name,c.Discipline,g.RegisteredUtc FROM Registration g
            JOIN Racer r ON r.Id=g.RacerId JOIN EventClass c ON c.Id=g.ClassId AND c.EventId=g.EventId
            WHERE g.EventId=$event ORDER BY c.Discipline,c.Name,r.Name,r.Id;
            """, ("$event", eventId));
        using var row = cmd.ExecuteReader();
        var result = new List<RosterEntry>();
        while (row.Read()) result.Add(new(Id(row, 0), row.GetString(1), row.GetString(2), Id(row, 3), row.GetString(4), row.GetString(5), row.GetString(6)));
        return result;
    }

    public string RosterCsv(RaceDay day)
    {
        var output = new StringBuilder();
        output.AppendLine("EventId,EventName,EventDate,Track,ClassId,ClassName,Discipline,RacerId,RacerName,Nickname,RegisteredUtc");
        foreach (var row in Roster(day.Id))
            output.AppendLine(string.Join(',', new[] { day.Id.ToString("D"), day.Name, day.Date, day.Track, row.ClassId.ToString("D"), row.ClassName, row.Discipline, row.RacerId.ToString("D"), row.Name, row.Nickname, row.RegisteredUtc }.Select(Csv)));
        return output.ToString();
    }

    // Quote CSV syntax; prevent spreadsheet formula evaluation on user-entered labels.
    private static string Csv(string value)
    {
        if (value.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@' || value.StartsWith('\t') || value.StartsWith('\r') || value.StartsWith('\n')) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    public void Backup(string destination)
    {
        destination = Path.GetFullPath(destination);
        if (string.Equals(destination, DatabasePath, StringComparison.OrdinalIgnoreCase) || File.Exists(destination)) throw new InvalidOperationException("Choose a new backup filename.");
        using var source = Open();
        using var target = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = destination, Pooling = false }.ToString());
        target.Open();
        source.BackupDatabase(target);
    }
}
