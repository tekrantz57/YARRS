using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.VisualBasic.FileIO;

namespace Yarrs.Storage;

public sealed record Score(string Name, string Car="", int? Place=null, int? Laps=null, int? BestMs=null,
    long? ReactionUs=null, long? ElapsedUs=null, long? SpeedX100=null, int Samples=0, double? SigmaMs=null);

public sealed record Archive(string Source, string Key, string Title, string Stamp, string Format,
    bool Simulated, bool UnknownSource, List<Score> Scores, byte[] Data, string PayloadHash)
{
    public string Hash => Convert.ToHexString(SHA256.HashData(Data));
    public string Discipline => Format=="Drag" ? "Drag" : "Circuit";
    public string[] Names => Scores.Select(s=>s.Name).Distinct().ToArray();
    private static string Text(JsonElement node,string name) => node.GetProperty(name).GetString() ?? throw new InvalidDataException(name);
    private static long? Number(JsonElement node,string name) => node.TryGetProperty(name,out var n) && n.ValueKind!=JsonValueKind.Null ? n.GetInt64() : null;
    private static string Fingerprint(object? data) => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(data)));
    private static object? Ordered(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => value.EnumerateObject().OrderBy(p=>p.Name,StringComparer.Ordinal).ToDictionary(p=>p.Name,p=>Ordered(p.Value)),
        JsonValueKind.Array => value.EnumerateArray().Select(Ordered).ToArray(),
        _ => value
    };

    public static Archive Read(string path, string installation)
    {
        if (string.IsNullOrWhiteSpace(installation)) throw new ArgumentException("Identify the source installation.");
        byte[] data=File.ReadAllBytes(path);
        bool csv=path.EndsWith(".csv",StringComparison.OrdinalIgnoreCase);
        using var doc=csv ? FromCsv(data) : JsonDocument.Parse(data.AsMemory(data.AsSpan().StartsWith(System.Text.Encoding.UTF8.Preamble) ? 3 : 0));
        var root=doc.RootElement;
        int version=root.GetProperty("schemaVersion").GetInt32();
        bool drag=root.TryGetProperty("tournamentReport",out var race);
        if (drag==root.TryGetProperty("race",out var circuit) || version<1 || version>(drag?3:5))
            throw new InvalidDataException("Unsupported or ambiguous result schema.");
        string source=(drag?"Drag/":"YATSS/")+installation.Trim().ToUpperInvariant();
        string title,stamp,format,key;
        bool simulated=false,unknown=false;
        var scores=new List<Score>();
        if (drag)
        {
            if (Text(race,"status")!="COMPLETE") throw new InvalidDataException("Only completed tournaments can be imported.");
            var tournament=race.GetProperty("tournament");
            title=Text(tournament,"name");
            stamp=race.GetProperty("createdAt").GetDateTimeOffset().UtcDateTime.ToString("O",CultureInfo.InvariantCulture);
            key=$"{source}/{tournament.GetProperty("id").GetInt64()}/{stamp}";
            format="Drag";
            var rows=race.GetProperty("rows").EnumerateArray().ToArray();
            var positions=new HashSet<(int,int,int)>();
            int last=rows.Max(r=>r.GetProperty("roundNumber").GetInt32());
            foreach(var row in rows)
            {
                int round=row.GetProperty("roundNumber").GetInt32();
                if(!positions.Add((round,row.GetProperty("heatNumber").GetInt32(),row.GetProperty("laneNumber").GetInt32())))
                    throw new InvalidDataException("Duplicate tournament lane result.");
                bool bye=row.GetProperty("isBye").GetBoolean();
                var origin=row.TryGetProperty("source",out var src)?src.GetString():"Unknown";
                simulated |= origin=="Simulated";
                unknown |= !bye && origin is not ("Controller" or "Simulated");
                bool eligible=!bye && row.GetProperty("legality").GetString()=="Legal";
                bool won=round==last && row.GetProperty("advanced").GetBoolean();
                scores.Add(new(Text(row,"racerName"),Text(row,"carName"),won?1:null,
                    ReactionUs:eligible?Number(row,"reactionMicroseconds"):null,ElapsedUs:eligible?Number(row,"elapsedMicroseconds"):null,
                    SpeedX100:eligible?Number(row,"speedMphX100"):null));
            }
            if(scores.Count(s=>s.Place==1)!=1) throw new InvalidDataException("Expected a single confirmed tournament winner.");
        }
        else
        {
            race=circuit;
            title=Text(race,"raceName");
            stamp=Text(race,"createdLocal");
            _=race.GetProperty("createdLocal").GetDateTime();
            format=race.TryGetProperty("format",out var f)?f.GetString()!:"HeatRace";
            if(format is not ("HeatRace" or "LapFinish" or "CombinedDistance")) throw new InvalidDataException("Unknown race format.");
            unknown=true;
            string stem=Path.GetFileNameWithoutExtension(path);
            if(csv && stem.EndsWith("_results",StringComparison.OrdinalIgnoreCase)) stem=stem[..^8];
            Guid.TryParseExact(stem.Split('_').Last(),"N",out var eventId);
            var receipt=Path.Combine(Path.GetDirectoryName(path)??"",stem+".yatss-export");
            if(File.Exists(receipt))
            {
                using var metadata=JsonDocument.Parse(File.ReadAllBytes(receipt));
                var bundle=metadata.RootElement;
                var id=bundle.GetProperty("eventId").GetGuid();
                var file=bundle.GetProperty("files").EnumerateArray().Single(x=>Text(x,"name")==Path.GetFileName(path));
                if(id==Guid.Empty || (eventId!=Guid.Empty && id!=eventId) ||
                    !string.Equals(Text(file,"sha256"),Convert.ToHexString(SHA256.HashData(data)),StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("YATSS receipt mismatch.");
                eventId=id;
            }
            key=eventId==Guid.Empty ? $"{source}/{stamp}/{format}/{title}" : $"YATSS/{eventId:D}";
            var laps=race.GetProperty("laps").EnumerateArray().Where(l=>l.GetProperty("fastestLapEligible").GetBoolean())
                .ToLookup(l=>Text(l,"racerName"),l=>Number(l,"lapMilliseconds"));
            var standings=race.GetProperty(format switch { "LapFinish"=>"lapFinishStandings","CombinedDistance"=>"distanceStandings",_=>"racers" });
            foreach(var row in standings.EnumerateArray())
            {
                string name=Text(row,"racerName");
                var samples=laps[name].Where(x=>x>0).Select(x=>(double)x!.Value).ToArray();
                double mean=samples.Length>0?samples.Average():0;
                int place=format=="LapFinish"?row.GetProperty("place").GetInt32():scores.Count+1;
                int count=row.GetProperty(format switch { "LapFinish"=>"completedLaps","CombinedDistance"=>"raceLaps",_=>"totalLaps" }).GetInt32();
                if(format=="CombinedDistance" && Number(row,"finalPartialHundredths")==null) throw new InvalidDataException("Unapproved distance.");
                scores.Add(new(name, Place:place, Laps:count, BestMs:samples.Length>0?(int)samples.Min():null,
                    Samples:samples.Length,SigmaMs:samples.Length>1?Math.Sqrt(samples.Sum(x=>(x-mean)*(x-mean))/samples.Length):null));
            }
            if(scores.Select(x=>x.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=scores.Count || scores.Count(x=>x.Place==1)!=1)
                throw new InvalidDataException("Ambiguous circuit standings.");
        }
        if(scores.Count==0 || scores.Any(s=>string.IsNullOrWhiteSpace(s.Name))) throw new InvalidDataException("Missing race participants.");
        return new(source,key,title,stamp,format,simulated,unknown,scores,data,Fingerprint(Ordered(race)));
    }

    // Import complete Drag CSV or a YATSS results table with explicit final places.
    // Never synthesize timed laps or fractional distance from aggregate rows.
    private static JsonDocument FromCsv(byte[] data)
    {
        using var parser=new TextFieldParser(new MemoryStream(data)) { TrimWhiteSpace=false };
        parser.SetDelimiters(",");
        var header=parser.ReadFields() ?? throw new InvalidDataException("Empty CSV.");
        var rows=new List<Dictionary<string,string>>();
        while(!parser.EndOfData)
        {
            var values=parser.ReadFields()!;
            if(values.Length!=header.Length) throw new InvalidDataException("Malformed CSV row.");
            rows.Add(header.Zip(values).ToDictionary(p=>p.First,p=>p.Second));
        }
        string Same(string field)=>rows.Select(r=>r[field]).Distinct().Single();
        long? Optional(Dictionary<string,string> row,string field)=>string.IsNullOrEmpty(row.GetValueOrDefault(field))?null:long.Parse(row[field],CultureInfo.InvariantCulture);
        if(header.Contains("TournamentId"))
            return JsonDocument.Parse(JsonSerializer.SerializeToUtf8Bytes(new {schemaVersion=3,tournamentReport=new {
                status=Same("Status"),createdAt=Same("TournamentCreatedUtc"),tournament=new {id=long.Parse(Same("TournamentId")),name=Same("TournamentName")},
                rows=rows.Select(r=>new {roundNumber=int.Parse(r["Round"]),heatNumber=int.Parse(r["Heat"]),laneNumber=int.Parse(r["Lane"]),
                    racerName=r["Racer"],carName=r["Car"],isBye=bool.Parse(r["IsBye"]),advanced=bool.Parse(r["Advanced"]),legality=r["Legality"],
                    source=r.GetValueOrDefault("ResultSource","Unknown"),reactionMicroseconds=Optional(r,"ReactionMicroseconds"),
                    elapsedMicroseconds=Optional(r,"ElapsedMicroseconds"),speedMphX100=Optional(r,"SpeedMphX100")})}}));
        string format=header.Contains("RaceFormat")?Same("RaceFormat"):"HeatRace";
        if(format=="CombinedDistance") throw new InvalidDataException("Combined Distance requires the JSON archive.");
        var standings=rows.GroupBy(r=>r["Racer"]).Select(g=>{
            var last=g.OrderBy(r=>int.Parse(r["Heat"])).Last();
            int count=int.Parse(last["TotalLaps"]);
            return new {racerName=g.Key,place=g.Select(r=>int.Parse(r["FinalPlace"])).Distinct().Single(),totalLaps=count,completedLaps=count};
        }).OrderBy(r=>r.place).ToArray();
        if(format=="HeatRace" && !standings.Select(s=>s.place).SequenceEqual(Enumerable.Range(1,standings.Length)))
            throw new InvalidDataException("Incomplete CSV standings.");
        return JsonDocument.Parse(JsonSerializer.SerializeToUtf8Bytes(new {schemaVersion=5,race=new {raceName=Same("RaceName"),createdLocal=Same("CreatedLocal"),format,
            racers=standings,lapFinishStandings=standings,laps=Array.Empty<object>()}}));
    }
}

