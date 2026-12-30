using System.Data;
using Microsoft.Data.Sqlite;

namespace Yarrs.Storage;

public sealed partial class RegistrationStore
{
    public string ImportStatus(Archive a)
    {
        using var db=Open();
        return Check(db,null,a);
    }

    private static string Check(SqliteConnection db,SqliteTransaction? tx,Archive a)
    {
        using var cmd=Command(db,tx,"""
            SELECT SourceKey,Hash,PayloadHash FROM Race
            WHERE Hash=$hash OR SourceKey=$key OR PayloadHash=$payload OR (Source=$src AND Stamp=$time)
            ORDER BY Hash=$hash DESC,SourceKey=$key DESC LIMIT 1
            """,("$hash",a.Hash),("$key",a.Key),("$payload",a.PayloadHash),("$src",a.Source),("$time",a.Stamp));
        using var r=cmd.ExecuteReader();
        if(!r.Read()) return "New";
        if(r.GetString(1)==a.Hash || (r.GetString(0)==a.Key && r.GetString(2)==a.PayloadHash)) return "Already imported";
        return "Possible duplicate or changed result. Existing race preserved.";
    }

    public Guid? PriorMapping(string source,string alias)
    {
        using var db=Open();
        using var cmd=Command(db,null,"SELECT RacerId FROM SourceAlias WHERE Source=$source AND ExternalKey=$key",("$source",source),("$key",alias));
        return cmd.ExecuteScalar() is string id ? Guid.Parse(id) : null;
    }

    public bool Import(Archive a, Guid classId, IReadOnlyDictionary<string,Guid> mapping,bool official)
    {
        using var db=Open();
        using var tx=db.BeginTransaction();
        string status=Check(db,tx,a);
        if(status=="Already imported") return false;
        if(status!="New") throw new InvalidOperationException(status);
        if(official && a.Simulated) throw new InvalidOperationException("Simulated or mixed races cannot enter official statistics.");
        if(a.Names.Any(n=>!mapping.ContainsKey(n)) || a.Names.Select(n=>mapping[n]).Distinct().Count()!=a.Names.Length)
            throw new InvalidOperationException("Resolve every racer to a distinct identity.");
        var id=Guid.NewGuid();
        using var race=Command(db,tx,"""
            INSERT INTO Race SELECT $id,$key,$hash,$payload,$source,$title,$stamp,d.LayoutId,c.CategoryId,$format,$official,$raw,$now
            FROM EventClass c JOIN RaceDay d ON d.Id=c.EventId WHERE c.Id=$class AND c.Discipline=$discipline
            """,("$id",id),("$key",a.Key),("$hash",a.Hash),("$payload",a.PayloadHash),("$source",a.Source),
            ("$title",a.Title),("$stamp",a.Stamp),("$format",a.Format),("$official",official),("$raw",a.Data),
            ("$now",Now()),("$class",classId),("$discipline",a.Discipline));
        if(race.ExecuteNonQuery()!=1) throw new InvalidOperationException("Choose a class matching the race discipline.");
        foreach(var name in a.Names)
        {
            using var link=Command(db,tx,"INSERT INTO SourceAlias VALUES($source,$name,$racer) ON CONFLICT DO NOTHING",
                ("$source",a.Source),("$name",name),("$racer",mapping[name]));
            link.ExecuteNonQuery();
        }
        foreach(var s in a.Scores)
        {
            using var score=Command(db,tx,"INSERT INTO RaceResult VALUES($race,$racer,$alias,$car,$place,$laps,$best,$reaction,$elapsed,$speed,$samples,$sigma)",
                ("$race",id),("$racer",mapping[s.Name]),("$alias",s.Name),("$car",s.Car),("$place",s.Place),("$laps",s.Laps),
                ("$best",s.BestMs),("$reaction",s.ReactionUs),("$elapsed",s.ElapsedUs),("$speed",s.SpeedX100),("$samples",s.Samples),("$sigma",s.SigmaMs));
            score.ExecuteNonQuery();
        }
        tx.Commit();
        return true;
    }

    public DataTable Report(string view, Guid? racer=null)
    {
        using var db=Open();
        string sql=view switch
        {
            "Attendance" => """
                SELECT r.Name,r.Nickname,r.Id AS RacerId,count(distinct g.EventId) AS Events,count(*) AS Registrations
                FROM Registration g JOIN Racer r ON r.Id=g.RacerId WHERE $racer IS NULL OR r.Id=$racer GROUP BY r.Id ORDER BY r.Name
                """,
            "Personal bests" => """
                SELECT r.Name,r.Nickname,t.Name AS Track,l.Name AS Configuration,c.Name AS Class,c.Discipline,a.Format,s.CarName AS Car,
                    count(distinct a.Id) AS Races,count(distinct CASE WHEN s.Place=1 THEN a.Id END) AS Wins,
                    min(s.BestMs) AS BestLapMs,min(s.ReactionUs) AS ReactionUs,min(s.ElapsedUs) AS ElapsedUs,max(s.SpeedX100)/100.0 AS MPH,r.Id AS RacerId
                FROM RaceResult s JOIN Race a ON s.RaceId=a.Id JOIN Racer r ON r.Id=s.RacerId JOIN Layout l ON a.LayoutId=l.Id
                JOIN Track t ON t.Id=l.TrackId JOIN Category c ON c.Id=a.CategoryId WHERE a.Official=1 AND ($racer IS NULL OR r.Id=$racer)
                GROUP BY r.Id,l.Id,c.Id,a.Format,s.CarName ORDER BY r.Name,t.Name
                """,
            _ => """
                SELECT a.Stamp,a.Title,CASE a.Official WHEN 1 THEN 'Official' ELSE 'Excluded' END AS Status,r.Name,r.Nickname,
                    t.Name AS Track,l.Name AS Configuration,c.Name AS Class,c.Discipline,a.Format,s.CarName AS Car,s.Place,s.Laps,s.BestMs,s.Samples,
                    round(s.SigmaMs,2) AS LapStdDevMs,s.ReactionUs,s.ElapsedUs,s.SpeedX100/100.0 AS MPH,a.Source,r.Id AS RacerId
                FROM RaceResult s JOIN Race a ON s.RaceId=a.Id JOIN Racer r ON r.Id=s.RacerId JOIN Layout l ON a.LayoutId=l.Id
                JOIN Track t ON t.Id=l.TrackId JOIN Category c ON c.Id=a.CategoryId WHERE $racer IS NULL OR r.Id=$racer ORDER BY a.Stamp DESC,s.Place,r.Name
                """
        };
        using var cmd=Command(db,null,sql,("$racer",racer));
        using var reader=cmd.ExecuteReader();
        var data=new DataTable();
        for(int i=0;i<reader.FieldCount;i++) data.Columns.Add(reader.GetName(i),typeof(object));
        while(reader.Read()) { var values=new object[reader.FieldCount];reader.GetValues(values);data.Rows.Add(values); }
        return data;
    }

    public void ExportReport(DataTable table,string path)
    {
        var lines=new List<string>{string.Join(",",table.Columns.Cast<DataColumn>().Select(c=>Csv(c.ColumnName)))};
        foreach(DataRow row in table.Rows) lines.Add(string.Join(",",row.ItemArray.Select(x=>Csv(Convert.ToString(x,System.Globalization.CultureInfo.InvariantCulture)??""))));
        WriteCsv(path,string.Join(Environment.NewLine,lines));
    }
}
