using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Yarrs.Storage;

public sealed record GarageCar(Guid Id, Guid RacerId, string Name, string? Discipline, string PreferredClass, int? DefaultDialMs, string? RetiredUtc=null)
{
    public string Dial => DefaultDialMs.HasValue ? (DefaultDialMs.Value / 1000m).ToString("0.000",CultureInfo.InvariantCulture) : "";
    public override string ToString() => string.Join("  /  ", new[] { RetiredUtc==null ? "" : "[Retired]", Name, Discipline ?? "Unclassified", PreferredClass, Dial=="" ? "" : Dial+" s" }.Where(x=>x.Length>0));

    public static int? ParseDial(string input)
    {
        input=input.Trim();
        if (input.Length==0) return null;
        if (!decimal.TryParse(input,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out var seconds)
            || seconds<=0 || seconds>int.MaxValue/1000m || seconds*1000m!=decimal.Truncate(seconds*1000m))
            throw new ArgumentException("Enter positive seconds to the nearest millisecond, such as 1.250, or leave blank.");
        return (int)(seconds*1000m);
    }
}

public sealed partial class RegistrationStore
{
    public List<GarageCar> Garage(Guid racer, bool includeRetired=false)
    {
        using var db=Open();
        using var cmd=Command(db,null,"SELECT Id,Name,PreferredClass,DefaultDialMs,Discipline,RetiredUtc FROM Car WHERE RacerId=$r AND ($all OR RetiredUtc IS NULL) ORDER BY RetiredUtc IS NOT NULL,Name",("$r",racer),("$all",includeRetired));
        using var row=cmd.ExecuteReader();
        var result=new List<GarageCar>();
        while(row.Read()) result.Add(new(Id(row,0),racer,row.GetString(1),row.IsDBNull(4)?null:row.GetString(4),row.GetString(2),row.IsDBNull(3)?null:row.GetInt32(3),row.IsDBNull(5)?null:row.GetString(5)));
        return result;
    }

    public void SetCarRetired(Guid racer, Guid car, bool retired)
    {
        using var db=Open();
        using var cmd=Command(db,null,"""
            UPDATE Car SET RetiredUtc=$stamp
            WHERE Id=$id AND RacerId=$racer AND (RetiredUtc IS NULL)=$retire
            """, ("$stamp",retired ? Now() : null), ("$id",car), ("$racer",racer), ("$retire",retired));
        if(cmd.ExecuteNonQuery()!=1)
            throw new InvalidOperationException("Car unavailable or status already changed. Select the car again.");
    }

    public GarageCar SaveCar(Guid racer,Guid? id,string name,string discipline,string preferredClass,int? defaultDialMs)
    {
        if(discipline is not ("Drag" or "Circuit")) throw new ArgumentException("Choose Drag or Circuit.");
        if(discipline=="Circuit" && defaultDialMs.HasValue) throw new ArgumentException("Only drag cars use dial-ins.");
        if(defaultDialMs is <100 or >60000) throw new ArgumentException("Drag dial-ins range from 0.100 to 60.000 seconds.");
        var car=new GarageCar(id??Guid.NewGuid(),racer,Required(name,"Car name or number"),discipline,preferredClass.Trim(),defaultDialMs);
        using var db=Open();
        using var cmd=Command(db,null,id.HasValue
            ? "UPDATE Car SET Name=$n,Discipline=$sport,PreferredClass=$c,DefaultDialMs=$d WHERE Id=$id AND RacerId=$r AND RetiredUtc IS NULL"
            : "INSERT INTO Car(Id,RacerId,Name,Discipline,PreferredClass,DefaultDialMs) VALUES($id,$r,$n,$sport,$c,$d)",
            ("$sport",discipline),("$id",car.Id),("$r",racer),("$n",car.Name),("$c",car.PreferredClass),("$d",defaultDialMs));
        try
        {
            if(cmd.ExecuteNonQuery()!=1) throw new InvalidOperationException("Select an active car belonging to this racer.");
        }
        catch(SqliteException ex) when(ex.SqliteExtendedErrorCode==2067)
        {
            throw new InvalidOperationException("This racer already has a car with that name or number. Check Show retired to find older cars.",ex);
        }
        return car;
    }

    public string DragEntriesCsv(RaceDay day)
    {
        using var db=Open();
        using var cmd=Command(db,null,"""
            SELECT e.ClassId,c.Name,e.RacerId,r.Name,e.CarId,a.Name,a.DefaultDialMs
            FROM RaceEntry e JOIN EventClass c ON c.Id=e.ClassId JOIN Racer r ON r.Id=e.RacerId
            JOIN Car a ON a.Id=e.CarId AND a.RacerId=e.RacerId
            WHERE e.EventId=$day AND c.Discipline='Drag' ORDER BY c.Name,r.Name,a.Name
            """,("$day",day.Id));
        using var row=cmd.ExecuteReader();
        var csv=new StringBuilder("EventId,EventName,Track,Configuration,ClassId,ClassName,RacerId,RacerName,CarId,CarName,DefaultDialMs").AppendLine();
        while(row.Read())
        {
            string[] fields=[day.Id.ToString(),day.Name,day.Track,day.Configuration,row.GetString(0),row.GetString(1),
                row.GetString(2),row.GetString(3),row.GetString(4),row.GetString(5),
                row.IsDBNull(6)?"":row.GetInt32(6).ToString(CultureInfo.InvariantCulture)];
            csv.AppendLine(string.Join(",",fields.Select(Csv)));
        }
        return csv.ToString();
    }

    public void ExportDragEntries(RaceDay day,string path) => WriteCsv(path,DragEntriesCsv(day));
}