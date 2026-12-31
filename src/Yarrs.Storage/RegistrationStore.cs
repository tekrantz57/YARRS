using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Yarrs.Core;

namespace Yarrs.Storage;

public sealed record Racer(Guid Id, string Name, string Nickname, string Contact)
{
    public override string ToString() => string.IsNullOrEmpty(Nickname) ? Name : $"{Name} ({Nickname})";
}
public sealed record Credential(Guid Id, Guid RacerId, CredentialKey Key, string ActivatedUtc, string? RevokedUtc)
{
    public string Label => Key.IsRfid ? Key.ToString() : $"{Key.Kind} [{Id.ToString("N")[..8]}]";
    public override string ToString() => $"{Label} — {(RevokedUtc == null ? "Active" : "Revoked")}";
}
public sealed record RaceDay(Guid Id, string Name, string Date, string Track, string Configuration = "Standard")
{
    public override string ToString() => $"{Date} — {Name} ({Track} / {Configuration})";
}
public sealed record EventClass(Guid Id, Guid EventId, string Name, string Discipline)
{
    public override string ToString() => $"{Name} ({Discipline})";
}
public sealed record RosterEntry(Guid RacerId, string Name, string Nickname, Guid ClassId,
    string ClassName, string Discipline, string RegisteredUtc, string Cars = "");

public sealed partial class RegistrationStore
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
        ValidateAndBackUp(db);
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
        if (schema < 2) Migrate(db, transaction);
        if (schema < 3) MigrateCredentials(db, transaction);
        if (schema < 4)
        {
            using var garage = Command(db, transaction, """
                ALTER TABLE Car ADD COLUMN PreferredClass TEXT NOT NULL DEFAULT '';
                ALTER TABLE Car ADD COLUMN DefaultDialMs INTEGER CHECK(DefaultDialMs BETWEEN 1 AND 2147483647);
                PRAGMA user_version=4;
                """);
            garage.ExecuteNonQuery();
        }
        if (schema < 5)
        {
            using var discipline = Command(db, transaction, """
                ALTER TABLE Car ADD COLUMN Discipline TEXT CHECK(Discipline IN ('Drag','Circuit'));
                PRAGMA user_version=5;
                """);
            discipline.ExecuteNonQuery();
        }
        if (schema < 6)
        {
            using var retire = Command(db, transaction, "ALTER TABLE Car ADD COLUMN RetiredUtc TEXT; PRAGMA user_version=6;");
            retire.ExecuteNonQuery();
        }
        if (schema < 7) MigrateDesk(db, transaction);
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
    private static string Now() => DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture);
    private static Guid Id(SqliteDataReader row, int column) => Guid.Parse(row.GetString(column));

    public Racer SaveRacer(Guid? id, string name, string nickname, string contact,
        IEnumerable<CredentialKey>? addCards = null, IEnumerable<Guid>? revokeCards = null)
    {
        var racer = new Racer(id ?? Guid.NewGuid(), Required(name, "Name"), nickname.Trim(), contact.Trim());
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = Command(db, tx, id.HasValue
            ? "UPDATE Racer SET Name=$name, Nickname=$nick, Contact=$contact WHERE Id=$id;"
            : "INSERT INTO Racer(Id,Name,Nickname,Contact) VALUES($id,$name,$nick,$contact);",
            ("$id", racer.Id), ("$name", racer.Name), ("$nick", racer.Nickname), ("$contact", racer.Contact));
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("Racer no longer exists.");
        foreach (var credentialId in revokeCards ?? [])
        {
            using var revoke = Command(db, tx, "UPDATE Credential SET RevokedUtc=$now WHERE Id=$id AND RacerId=$racer AND Kind='rfid' AND RevokedUtc IS NULL;",
                ("$now", Now()), ("$id", credentialId), ("$racer", racer.Id));
            if (revoke.ExecuteNonQuery() != 1) throw new InvalidOperationException("Card changed. Reopen the racer and try again.");
        }
        foreach (var key in addCards ?? [])
        {
            if (!key.IsRfid) throw new ArgumentException("Only RFID cards can be added here.");
            AssignCredential(db, tx, racer.Id, key, null);
        }
        tx.Commit();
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

    public Racer? FindRacerByUid(string uid) => FindRacer(CredentialKey.Rfid(uid));

    public Racer? FindRacer(CredentialKey key)
    {
        using var db = Open();
        using var cmd = Command(db, null, "SELECT r.Id,r.Name,r.Nickname,r.Contact FROM Racer r JOIN Credential c ON c.RacerId=r.Id WHERE c.Kind=$kind AND c.Scope=$scope AND c.Identifier=$identifier AND c.RevokedUtc IS NULL;", ("$kind", key.Kind), ("$scope", key.Scope), ("$identifier", key.Identifier));
        using var row = cmd.ExecuteReader();
        return row.Read() ? ReadRacer(row) : null;
    }

    public List<Credential> Credentials(Guid racerId)
    {
        using var db = Open();
        using var cmd = Command(db, null, "SELECT Id,RacerId,Kind,Scope,Identifier,ActivatedUtc,RevokedUtc FROM Credential WHERE RacerId=$racer ORDER BY RevokedUtc IS NOT NULL, ActivatedUtc, Id;", ("$racer", racerId));
        using var row = cmd.ExecuteReader();
        var result = new List<Credential>();
        while (row.Read()) result.Add(new(Id(row, 0), Id(row, 1), new CredentialKey(row.GetString(2), row.GetString(3), row.GetString(4)), row.GetString(5), row.IsDBNull(6) ? null : row.GetString(6)));
        return result;
    }

    public void AssignCredential(Guid racerId, string uid, Guid? replaceCredentialId = null)
    {
        AssignCredential(racerId, CredentialKey.Rfid(uid), replaceCredentialId);
    }

    // Replacement and revocation commit together.
    public void AssignCredential(Guid racerId, CredentialKey key, Guid? replaceCredentialId = null)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        AssignCredential(db, tx, racerId, key, replaceCredentialId);
        tx.Commit();
    }

    private static void AssignCredential(SqliteConnection db, SqliteTransaction tx, Guid racerId, CredentialKey key, Guid? replaceCredentialId)
    {
        using (var active = Command(db, tx, "SELECT Id FROM Credential WHERE Kind=$kind AND Scope=$scope AND Identifier=$identifier AND RevokedUtc IS NULL;", ("$kind", key.Kind), ("$scope", key.Scope), ("$identifier", key.Identifier)))
            if (active.ExecuteScalar() != null) throw new InvalidOperationException("That credential is already assigned. Revoke it explicitly before reassignment.");
        string now = Now();
        if (replaceCredentialId.HasValue)
        {
            using var revoke = Command(db, tx, "UPDATE Credential SET RevokedUtc=$now WHERE Id=$id AND RacerId=$racer AND Kind=$kind AND RevokedUtc IS NULL;", ("$kind", key.Kind), ("$now", now), ("$id", replaceCredentialId.Value), ("$racer", racerId));
            if (revoke.ExecuteNonQuery() != 1) throw new InvalidOperationException("Select an active credential of the same type for this racer.");
        }
        using var cmd = Command(db, tx, "INSERT INTO Credential(Id,RacerId,Kind,Scope,Identifier,ActivatedUtc) VALUES($id,$racer,$kind,$scope,$identifier,$now);", ("$id", Guid.NewGuid()), ("$racer", racerId), ("$kind", key.Kind), ("$scope", key.Scope), ("$identifier", key.Identifier), ("$now", now));
        cmd.ExecuteNonQuery();
    }

    public void RevokeCredential(Guid racerId, Guid credentialId)
    {
        using var db = Open();
        using var cmd = Command(db, null, "UPDATE Credential SET RevokedUtc=$now WHERE Id=$id AND RacerId=$racer AND RevokedUtc IS NULL;", ("$now", Now()), ("$id", credentialId), ("$racer", racerId));
        if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException("The selected active credential no longer exists.");
    }

    public RaceDay CreateEvent(string name, DateOnly date, string track, string configuration = "Standard", IEnumerable<string>? categories = null)
    {
        var day = new RaceDay(Guid.NewGuid(), Required(name, "Event name"), date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), Required(track, "Track"), Required(configuration,"Configuration"));
        using var db = Open();
        using var tx = db.BeginTransaction();
        SaveDay(db, tx, day, day.Configuration);
        foreach (string id in categories?.Distinct() ?? []) AttachClass(db, tx, day.Id, id);
        tx.Commit();
        return day;
    }

    public List<RaceDay> Events()
    {
        using var db = Open();
        using var cmd = Command(db, null, "SELECT d.Id,d.Name,d.Date,d.Track,l.Name FROM RaceDay d JOIN Layout l ON d.LayoutId=l.Id ORDER BY d.Date DESC,d.Name,d.Id;");
        using var row = cmd.ExecuteReader();
        var result = new List<RaceDay>();
        while (row.Read()) result.Add(new(Id(row, 0), row.GetString(1), row.GetString(2), row.GetString(3), row.GetString(4)));
        return result;
    }

    public EventClass CreateClass(Guid eventId, string name, string discipline)
    {
        if (discipline is not ("Drag" or "Circuit")) throw new ArgumentException("Select Drag or Circuit.");
        var item = new EventClass(Guid.NewGuid(), eventId, Required(name, "Class name"), discipline);
        using var db = Open();
        SaveClass(db, item);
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

    public bool Register(Guid eventId, Guid classId, Guid racerId) => RegisterMany(eventId, [classId], racerId) == 1;

    public bool Unregister(Guid eventId, Guid classId, Guid racerId)
        => ChangeEntries(racerId, [new EntryChange(eventId, classId, false)], true) != 0;

    public List<RosterEntry> Roster(Guid eventId)
    {
        using var db = Open();
        using var cmd = Command(db, null, """
            SELECT r.Id,r.Name,r.Nickname,c.Id,c.Name,c.Discipline,g.RegisteredUtc,
                coalesce((SELECT group_concat(car.Name, ', ') FROM RaceEntry e JOIN Car car ON car.Id=e.CarId WHERE e.EventId=g.EventId AND e.ClassId=g.ClassId AND e.RacerId=g.RacerId),'')
            FROM Registration g
            JOIN Racer r ON r.Id=g.RacerId JOIN EventClass c ON c.Id=g.ClassId AND c.EventId=g.EventId
            WHERE g.EventId=$event ORDER BY c.Discipline,c.Name,r.Name,r.Id;
            """, ("$event", eventId));
        using var row = cmd.ExecuteReader();
        var result = new List<RosterEntry>();
        while (row.Read()) result.Add(new(Id(row, 0), row.GetString(1), row.GetString(2), Id(row, 3), row.GetString(4), row.GetString(5), row.GetString(6), row.GetString(7)));
        return result;
    }

    public string RosterCsv(RaceDay day)
    {
        var output = new StringBuilder();
        output.AppendLine("EventId,EventName,EventDate,Track,ClassId,ClassName,Discipline,RacerId,RacerName,Nickname,RegisteredUtc,Cars,Configuration");
        foreach (var row in Roster(day.Id))
            output.AppendLine(string.Join(',', new[] { day.Id.ToString("D"), day.Name, day.Date, day.Track, row.ClassId.ToString("D"), row.ClassName, row.Discipline, row.RacerId.ToString("D"), row.Name, row.Nickname, row.RegisteredUtc, row.Cars, day.Configuration }.Select(Csv)));
        return output.ToString();
    }

    // Quote CSV syntax; prevent spreadsheet formula evaluation on user-entered labels.
    private static string Csv(string value)
    {
        if (value.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@' || value.StartsWith('\t') || value.StartsWith('\r') || value.StartsWith('\n')) value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }

    public void ExportRoster(RaceDay day, string path) => WriteCsv(path,RosterCsv(day));

    private void WriteCsv(string path, string csv)
    {
        path = Path.GetFullPath(path);
        if (!path.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || path.Equals(DatabasePath,StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a CSV file separate from the database.");
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp,csv, new UTF8Encoding(false));
            File.Move(temp,path,true);
        }
        finally { File.Delete(temp); }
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
