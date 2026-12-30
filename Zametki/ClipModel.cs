using System.Security.Cryptography;
namespace Zametki;

internal record Lease(long Value=0,string Unit="дней")
{
    public static readonly string[] Units={"минут","часов","дней","недель","месяцев","лет"};
    public string Caption
    {
        get{
            if(Value<=0)return "Бессрочно";
            var (one,few)=Unit switch{
                "минут"=>("минута","минуты"),"часов"=>("час","часа"),"недель"=>("неделя","недели"),
                "месяцев"=>("месяц","месяца"),"лет"=>("год","года"),_=>("день","дня")
            };
            var ending=Value%100 is >=11 and <=14?Unit:(Value%10) switch{1=>one,2 or 3 or 4=>few,_=>Unit};
            return Value+" "+ending;
        }
    }
    public long Until(long stamp)
    {
        if(Value<=0)return 0;
        var d=DateTimeOffset.FromUnixTimeMilliseconds(stamp);
        try{
            return (Unit switch {
                "минут"=>d.AddMinutes(Value),"часов"=>d.AddHours(Value),"недель"=>d.AddDays(Value*7d),
                "месяцев"=>d.AddMonths(checked((int)Value)),"лет"=>d.AddYears(checked((int)Value)),_=>d.AddDays(Value)
            }).ToUnixTimeMilliseconds();
        }catch(Exception e)when(e is ArgumentOutOfRangeException or OverflowException){return DateTimeOffset.MaxValue.ToUnixTimeMilliseconds();}
    }
}
internal record ClipPolicy
{
    public Lease Default {get;set;}=new();
    public Dictionary<string,Lease> ByType {get;set;}=new();
    public long Count {get;set;}
    public long Bytes {get;set;}
    public bool Pins {get;set;}=true;
    public bool Stars {get;set;}=true;
    public bool Albums {get;set;}=true;
    public void Resolve(Fragment c,bool describe=true)
    {
        var custom=ByType.GetValueOrDefault(c.Kind);
        var term=c.Own??c.Auto??custom??Default;
        var why=c.Own!=null?"Личный срок":c.Auto!=null?"Правило":custom!=null?"Срок типа":"Общий срок";
        var guard=c.Own?.Value==0?"Бессрочно для записи":Pins&&c.Pin?"Закреплено":Stars&&c.Star?"Избранное":Albums&&c.Groups.Count>0?"В коллекции":"";
        var when=term.Until(c.Last);
        c.Guard=guard!="";c.Due=c.Guard?0:when;
        if(!describe)return;
        c.Reason=c.Guard?guard+(when>0?" · срок отменён":""):why+" · "+(when==0?"бессрочно":Fragment.Date(when).ToString("dd.MM.yyyy HH:mm"));
    }
}
internal record ClipRule
{
    public bool Enabled=true,Skip;
    public string Name="",Kind="Все",Source="",Phrase="",Tag="",Album="";
    public long Above;
    public Lease? Term;
    public bool Matches(Fragment c)=> (Kind=="Все"||Kind==c.Kind)&&c.Source.Contains(Source,StringComparison.OrdinalIgnoreCase)
        &&(Above==0||c.Bytes>Above)&&c.Text.Contains(Phrase,StringComparison.OrdinalIgnoreCase);
}
internal record ClipView
{
    public string Sort="Копирование",Kind="Все",Source="",Tag="";
    public bool Reverse=true,Favorite;
    public int Days;
    public long Min,Max;
    public bool Extra=>Days!=0||Min!=0||Max!=0||Source!=""||Tag!=""||Favorite;
}
internal record ClipPrefs
{
    public bool HideAfterCopy=true;
    public bool Asked,Enabled,Private,Hello,Expanded,Top,Cursor,Remember,Hide=true;
    public long Pause;
    public string LastQuery="",LastSection="История",Theme="Как в заметках";
    public bool Glass=true,Motion=true,Time=true,Source=true;
    public int Lines=1,Thumb=34,Gap=7;
    public double SmallW=562,SmallH=610,WideW=1140,WideH=726,Side=191,Middle=438;
    public string Duplicates="Поднимать наверх",Exceptions="",Folder="";
    public long Single;
    public List<string> Off=new(),Albums=new();
    public List<ClipRule> Rules=new();
    public Dictionary<string,ClipView> Views=new();
    public ClipPolicy Policy=new();
    public bool Backups;
    public int Hours=24,KeepDays;
    public long BackupAt;
    public ClipView View(string id)=>Views.TryGetValue(id,out var view)?view:Views[id]=new();
    public bool Recording(long time)=>Asked&&Enabled&&!Private&&Pause<=time;
    public bool Excluded(string source)
    {
        string name=source.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)?source[..^4]:source;
        if(Regex.IsMatch(name,@"^(keepass|1password|bitwarden|dashlane|lastpass|roboform|enpass|protonpass|nordpass|keeperpassword|passwordsafe|pwsafe|sticky.?password|safeincloud)",RegexOptions.IgnoreCase))return true;
        return Exceptions.Split(new[]{',',';','\n','\r'},StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)
            .Any(s=>s.Equals(name,StringComparison.OrdinalIgnoreCase)||s.Equals(name+".exe",StringComparison.OrdinalIgnoreCase));
    }
    public bool ApplyRules(Fragment c)
    {
        if(Excluded(c.Source)||Off.Contains(c.Kind)||Single>0&&c.Bytes>Single)return false;
        var rules=Rules.Where(r=>r.Enabled&&r.Matches(c)).ToArray();
        if(rules.Any(r=>r.Skip))return false;
        c.Auto=rules.FirstOrDefault(r=>r.Term!=null)?.Term;
        foreach(var r in rules){
            if(r.Tag!="")c.Tags=Fragment.Join(c.Tags,r.Tag);
            if(r.Album!=""&&!c.Groups.Contains(r.Album))c.Groups.Add(r.Album);
        }
        return true;
    }
    public static readonly JsonSerializerOptions Json=new(){IncludeFields=true,IgnoreReadOnlyProperties=true};
    public ClipPrefs ClonePrefs()=>JsonSerializer.Deserialize<ClipPrefs>(JsonSerializer.Serialize(this,Json),Json)!;
}
internal sealed class Fragment
{
    public static readonly string[] Types={"Текст","Фото","Ссылки","Код","Файлы","Таблицы","Цвет","Шаблоны"};
    public static readonly string[] Sorts={"Копирование","Последняя вставка","Частота","Размер","Алфавит","Тип","Источник","Вручную"};
    public static long Now=>DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    public static DateTime Date(long ms)=>DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime;
    public static string Size(long bytes)=>bytes>=1048576?$"{bytes/1048576d:0.##} МБ":bytes>=1024?$"{bytes/1024d:0.#} КБ":bytes+" Б";
    public static string Join(params string[] values)=>string.Join(", ",values.SelectMany(v=>v.Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries)).Distinct(StringComparer.OrdinalIgnoreCase));
    public long Id,First,Last,Rank,Used,Bytes,Due,Copies=1,Uses;
    public int Position;
    public string Title="",Text="",Kind="Текст",Source="Неизвестно",Tags="",Comment="",Ocr="",Asset="",Hash="",Reason="";
    public bool Pin,Star,Trash,Guard;
    public long PolicyId;
    public bool Frozen=>PolicyId>0;
    public List<string> Groups=new();
    public Lease? Own,Auto;
    public byte[]? Image,Html,Rtf;
    public string[]? Paths;
    public double Order;
    public string Label=>Title!=""?Title:Text.Length>0?Text:Ocr!=""?Ocr:Kind=="Фото"?"Снимок экрана":Kind;
    public string Plain=>Text.Length>0?Text:Ocr;
    public static string Norm(string s)=>s.ToLowerInvariant().Replace('ё','е');
    public string IndexText=>Norm(string.Join("\n",Title,Text,Tags,Comment,Ocr,Source,Paths==null?"":string.Join("\n",Paths)));
    public static bool ColorValue(string s,out Color color)
    {
        color=Colors.Transparent;
        if(s.Length>45)return false;
        var v=s.Trim();
        if(Regex.IsMatch(v,"^#(?:[a-fA-F0-9]{3}|[a-fA-F0-9]{6}|[a-fA-F0-9]{8})$")){color=(Color)ColorConverter.ConvertFromString(v);return true;}
        var m=Regex.Match(v,@"^rgb\(\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\)$",RegexOptions.IgnoreCase);
        if(m.Success&&byte.TryParse(m.Groups[1].Value,out var r)&&byte.TryParse(m.Groups[2].Value,out var g)&&byte.TryParse(m.Groups[3].Value,out var b)){color=Color.FromRgb(r,g,b);return true;}
        return false;
    }
    public void Prepare()
    {
        if(Paths!=null)Text=string.Join("\r\n",Paths);
        var s=Text.Trim();
        if(Kind!="Шаблоны")Kind=Paths!=null?"Файлы":Image!=null?"Фото":ColorValue(s,out _)?"Цвет":
            Regex.IsMatch(s,@"^(https?|ftp)://\S+$",RegexOptions.IgnoreCase)?"Ссылки":
            s.Contains('\t')&&s.Contains('\n')?"Таблицы":
            Regex.IsMatch(s,@"(?im)^\s*(class |const |let |var |public |def |function |import |select |using |async |#include |\x60{3})|=>|\{\s*\n|;\s*$")?"Код":"Текст";
        Bytes=Encoding.UTF8.GetByteCount(Text)+(long)(Image?.Length??0)+(Rtf?.Length??0)+(Html?.Length??0);
        if(Image!=null)Asset=Convert.ToHexString(SHA256.HashData(Image));
        using var sha=IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach(var part in new[]{Encoding.UTF8.GetBytes(Kind),Encoding.UTF8.GetBytes(Text),Html,Rtf,Encoding.ASCII.GetBytes(Asset)}){
            sha.AppendData(BitConverter.GetBytes(part?.Length??-1));if(part!=null)sha.AppendData(part);
        }
        Hash=Convert.ToHexString(sha.GetHashAndReset());
    }
}
internal static class ClipSecret
{
    public static byte[] Load(string file)=>ProtectedData.Unprotect(File.ReadAllBytes(file),null,DataProtectionScope.CurrentUser);
    public static void Save(string file,byte[] bytes)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllBytes(file+".tmp",ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser));
        File.Move(file+".tmp",file,true);
    }
}
