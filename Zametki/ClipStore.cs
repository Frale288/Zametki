using Microsoft.Data.Sqlite;
using System.Security.Cryptography;
namespace Zametki;

internal sealed class ChangedHistoryException:Exception;

internal record Cleanup(long Count,long Bytes,bool Blocked,long Reviewed=0,long Protected=0,long NextDue=0)
{
    // Called inside the transaction. Expiry can advance while the dialogs are open,
    // even if no one else has written to the database.
    internal Cleanup Verify(Cleanup? approved)
    {
        if(approved!=null&&this!=approved)throw new ChangedHistoryException();
        return this;
    }
}
internal partial class ClipStore(string root):IDisposable
{
    internal string FileName=>Path.Combine(root,"history.db");
    string KeyFile=>Path.Combine(root,"vault.key");
    SqliteConnection? db;
    SqliteTransaction? tx;
    string secret="";
    public Func<long> Clock=()=>Fragment.Now;
    public void Open()
    {
        if(db!=null)return;
        Directory.CreateDirectory(root);
        if(!File.Exists(KeyFile)){
            if(File.Exists(FileName))throw new IOException("Отсутствует ключ истории");
            ClipSecret.Save(KeyFile,RandomNumberGenerator.GetBytes(32));
        }
        secret=Convert.ToHexString(ClipSecret.Load(KeyFile));
        db=Connect(FileName,secret);
        db.CreateFunction<string,string,bool>("containsRu",(s,q)=>s.Contains(q,StringComparison.OrdinalIgnoreCase));
        Exec("""
            PRAGMA journal_mode=WAL;
            PRAGMA synchronous=FULL;
            PRAGMA secure_delete=ON;
            PRAGMA cache_size=-12288;
            CREATE TABLE IF NOT EXISTS saved_policy(id INTEGER PRIMARY KEY, policy TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS image(hash TEXT PRIMARY KEY,bytes BLOB NOT NULL);
            CREATE TABLE IF NOT EXISTS item(
              id INTEGER PRIMARY KEY AUTOINCREMENT,kind TEXT,txt TEXT,title TEXT,source TEXT,tags TEXT,comment TEXT,ocr TEXT,asset TEXT,
              hash TEXT,html BLOB,rtf BLOB,paths TEXT,groupset TEXT,own TEXT,auto TEXT,
              born INTEGER,last INTEGER,rank INTEGER,used INTEGER,copies INTEGER,uses INTEGER,bytes INTEGER,
              pin INTEGER,star INTEGER,trash INTEGER,guard INTEGER,due INTEGER,reason TEXT,frozen INTEGER,manual REAL,
              label TEXT,idx TEXT);
            CREATE INDEX IF NOT EXISTS recent ON item(trash,pin DESC,rank DESC,id DESC);
            CREATE INDEX IF NOT EXISTS bytype ON item(trash,kind,pin DESC,rank DESC,id DESC);
            CREATE INDEX IF NOT EXISTS dups ON item(hash,trash,last DESC);
            CREATE INDEX IF NOT EXISTS expire ON item(due) WHERE due>0;
            CREATE INDEX IF NOT EXISTS age ON item(last,id);
            CREATE INDEX IF NOT EXISTS images ON item(asset);
            CREATE VIRTUAL TABLE IF NOT EXISTS find USING fts5(idx,content='item',content_rowid='id',tokenize='trigram');
            CREATE TRIGGER IF NOT EXISTS added AFTER INSERT ON item BEGIN INSERT INTO find(rowid,idx) VALUES(new.id,new.idx);END;
            CREATE TRIGGER IF NOT EXISTS removed AFTER DELETE ON item BEGIN INSERT INTO find(find,rowid,idx) VALUES('delete',old.id,old.idx);END;
            CREATE TRIGGER IF NOT EXISTS edited AFTER UPDATE OF idx ON item WHEN old.idx<>new.idx BEGIN
                INSERT INTO find(find,rowid,idx) VALUES('delete',old.id,old.idx);
                INSERT INTO find(rowid,idx) VALUES(new.id,new.idx);END;
            PRAGMA user_version=11;
            """);
    }
    static SqliteConnection Connect(string path,string key,bool read=false)
    {
        var c=new SqliteConnection(new SqliteConnectionStringBuilder{DataSource=path,Password=key,Pooling=false,Mode=read?SqliteOpenMode.ReadOnly:SqliteOpenMode.ReadWriteCreate}.ToString());
        try{
            c.Open();
            using var q=c.CreateCommand();q.CommandText="PRAGMA cipher_version";
            if(q.ExecuteScalar() is not string)throw new CryptographicException();
            q.CommandText="PRAGMA temp_store=MEMORY;PRAGMA trusted_schema=OFF;";q.ExecuteNonQuery();
            return c;
        }catch{c.Dispose();throw;}
    }
    SqliteCommand Cmd(string sql,params object?[] values)
    {
        var cmd=db!.CreateCommand();cmd.CommandText=sql;cmd.Transaction=tx;
        for(int i=0;i<values.Length;i++)cmd.Parameters.AddWithValue("@p"+i,values[i]??DBNull.Value);
        return cmd;
    }
    void Exec(string sql,params object?[] values){using var c=Cmd(sql,values);c.ExecuteNonQuery();}
    internal long Scalar(string sql,params object?[] values){using var c=Cmd(sql,values);var v=c.ExecuteScalar();return v==null||v==DBNull.Value?0:Convert.ToInt64(v);}
    T Atom<T>(Func<T> action,bool rollback=false)
    {
        using var t=db!.BeginTransaction();tx=t;
        try{var result=action();if(rollback)t.Rollback();else t.Commit();return result;}finally{tx=null;}
    }
    static string Pack<T>(T value)=>JsonSerializer.Serialize(value,ClipPrefs.Json);
    static T? Unpack<T>(string text)=>JsonSerializer.Deserialize<T>(text,ClipPrefs.Json);
    const string Fields="id,kind,txt,title,source,tags,comment,ocr,asset,hash,paths,groupset,own,auto,born,last,rank,used,copies,uses,bytes,pin,star,trash,guard,due,reason,frozen,manual";
    static Fragment Read(SqliteDataReader r)=>new(){
        Id=r.GetInt64(0),Kind=r.GetString(1),Text=r.GetString(2),Title=r.GetString(3),Source=r.GetString(4),Tags=r.GetString(5),Comment=r.GetString(6),Ocr=r.GetString(7),
        Asset=r.GetString(8),Hash=r.GetString(9),Paths=Unpack<string[]>(r.GetString(10)),Groups=Unpack<List<string>>(r.GetString(11))!,
        Own=Unpack<Lease>(r.GetString(12)),Auto=Unpack<Lease>(r.GetString(13)),First=r.GetInt64(14),Last=r.GetInt64(15),Rank=r.GetInt64(16),Used=r.GetInt64(17),
        Copies=r.GetInt64(18),Uses=r.GetInt64(19),Bytes=r.GetInt64(20),Pin=r.GetBoolean(21),Star=r.GetBoolean(22),Trash=r.GetBoolean(23),Guard=r.GetBoolean(24),
        Due=r.GetInt64(25),Reason=r.GetString(26),PolicyId=r.GetInt64(27),Order=r.GetDouble(28)
    };
    public byte[]? Photo(string hash){using var cmd=Cmd("SELECT bytes FROM image WHERE hash=@p0",hash);return cmd.ExecuteScalar() as byte[];}
    public Fragment? Get(long id,bool image=true)
    {
        using var cmd=Cmd("SELECT "+Fields+",html,rtf FROM item WHERE id=@p0 AND (due=0 OR due>@p1)",id,Clock());
        using var r=cmd.ExecuteReader();if(!r.Read())return null;
        var c=Read(r);c.Html=r[29] as byte[];c.Rtf=r[30] as byte[];r.Close();
        if(image&&c.Asset!="")c.Image=Photo(c.Asset)??throw new InvalidDataException();
        return c;
    }
    void Put(Fragment c)
    {
        if(c.Image!=null)Exec("INSERT OR IGNORE INTO image VALUES(@p0,@p1)",c.Asset,c.Image);
        object?[] values={c.Kind,c.Text,c.Title,c.Source,c.Tags,c.Comment,c.Ocr,c.Asset,c.Hash,Pack(c.Paths),Pack(c.Groups),Pack(c.Own),Pack(c.Auto),c.First,c.Last,c.Rank,c.Used,c.Copies,c.Uses,c.Bytes,c.Pin,c.Star,c.Trash,c.Guard,c.Due,c.Reason,c.PolicyId,c.Order,Fragment.Norm(c.Label),c.IndexText,c.Html,c.Rtf};
        var cols=Fields[3..]+",label,idx,html,rtf";
        if(c.Id==0){
            c.Id=Scalar("INSERT INTO item("+cols+") VALUES("+string.Join(",",Enumerable.Range(0,values.Length).Select(i=>"@p"+i))+") RETURNING id",values);
        }else Exec("UPDATE item SET "+string.Join(",",cols.Split(',').Select((s,i)=>s+"=@p"+i))+" WHERE id="+c.Id,values);
    }
    ClipPolicy Effective(Fragment c,ClipPolicy current)
    {
        if(!c.Frozen)return current;
        using var cmd=Cmd("SELECT policy FROM saved_policy WHERE id=@p0",c.PolicyId);
        return cmd.ExecuteScalar() is string policy?Unpack<ClipPolicy>(policy)!:current;
    }
    public long Add(Fragment c,ClipPrefs p,bool external=true)
    {
        c.Prepare();if(c.Bytes==0||external&&!p.ApplyRules(c))return 0;
        var now=Clock();c.First=c.Rank=c.Last=now;c.Order=now;
        return Atom(()=>{
            long other=external&&p.Duplicates!="Каждая копия"?Scalar("SELECT id FROM item WHERE hash=@p0 AND trash=0 AND (due=0 OR due>@p1) ORDER BY last DESC,id DESC LIMIT 1",c.Hash,now):0;
            if(other!=0&&Get(other,false) is {} prior){
                prior.Last=now;prior.Copies++;prior.Source=c.Source;
                if(p.Duplicates=="Поднимать наверх")prior.Rank=now;
                prior.Auto=c.Auto;prior.Tags=Fragment.Join(prior.Tags,c.Tags);prior.Groups=prior.Groups.Union(c.Groups).ToList();c=prior;
            }
            Effective(c,p.Policy).Resolve(c);Put(c);
            LastClean=p.Policy.Count>0||p.Policy.Bytes>0?Sweep(p.Policy):new(0,0,false);
            return c.Id;
        });
    }
    public Cleanup LastClean=new(0,0,false);
    public Cleanup Change(IEnumerable<long> ids,ClipPolicy policy,Action<Fragment> fn,bool content=false,bool forecast=false,Cleanup? approved=null)
    {
        var clean=Atom(()=>{
            long reviewed=0,guarded=0;
            foreach(var id in ids)if(Get(id,content) is {} c){
                fn(c);if(content)c.Prepare();Effective(c,policy).Resolve(c);Put(c);
                reviewed++;if(c.Guard)guarded++;
            }
            return (Sweep(policy) with{Reviewed=reviewed,Protected=guarded,NextDue=Next()}).Verify(approved);
        },forecast);
        if(!forecast)LastClean=clean;
        return clean;
    }
    public void Use(long id)=>Exec("UPDATE item SET uses=uses+1,used=@p0 WHERE id=@p1",Clock(),id);
    public void Reorder(long moving,long dest,bool before)
    {
        Atom(()=>{
            Exec("CREATE TEMP TABLE IF NOT EXISTS seq(id INTEGER PRIMARY KEY,n INTEGER);DELETE FROM seq;INSERT INTO seq SELECT id,row_number() OVER(ORDER BY manual,id)*2 FROM item;");
            Exec("UPDATE item SET manual=(SELECT n FROM seq WHERE seq.id=item.id);UPDATE item SET manual=(SELECT n FROM seq WHERE id=@p1)+@p2 WHERE id=@p0;DROP TABLE seq",moving,dest,before?-1:1);
            return true;
        });
    }
    public Cleanup Album(string name,string replacement,ClipPolicy p,bool forecast=false,Cleanup? approved=null)
    {
        var ids=Ids("SELECT id FROM item WHERE EXISTS (SELECT 1 FROM json_each(groupset) WHERE value=@p0)",name);
        return Change(ids,p,c=>{c.Groups.Remove(name);if(replacement!=""&&!c.Groups.Contains(replacement))c.Groups.Add(replacement);},forecast:forecast,approved:approved);
    }
    long[] Ids(string sql,params object?[] args){using var cmd=Cmd(sql,args);using var r=cmd.ExecuteReader();var ids=new List<long>();while(r.Read())ids.Add(r.GetInt64(0));return ids.ToArray();}
    public static string Flip(string word)
    {
        const string en="qwertyuiop[]asdfghjkl;'zxcvbnm,.",ru="йцукенгшщзхъфывапролджэячсмитьбю";
        return new(word.Select(c=>en.IndexOf(c) is int p&&p>=0?ru[p]:ru.IndexOf(c) is int q&&q>=0?en[q]:c).ToArray());
    }
    public static string[] Terms(string query)=>Fragment.Norm(query).Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries).Distinct().ToArray();
    public List<Fragment> Search(string query,string section,ClipView v,int offset=0,int limit=80,CancellationToken cancel=default,List<long>? ids=null)
    {
        var args=new List<object>();
        string A(object o){args.Add(o);return "@p"+(args.Count-1);}
        var where=new List<string>{"trash="+(section=="Корзина"?"1":"0"),"(due=0 OR due>"+A(Clock())+")"};
        if(section=="Закреплённые")where.Add("pin=1");
        if(section=="Избранное"||v.Favorite)where.Add("star=1");
        if(section.StartsWith("@"))where.Add("EXISTS(SELECT 1 FROM json_each(groupset) WHERE value="+A(section[1..])+")");
        if(Fragment.Types.Contains(section))where.Add("kind="+A(section));
        if(v.Kind!="Все")where.Add("kind="+A(v.Kind));
        if(v.Days>0)where.Add("last>="+A(Clock()-v.Days*86400000L));
        if(v.Min>0)where.Add("bytes>="+A(v.Min));
        if(v.Max>0)where.Add("bytes<="+A(v.Max));
        if(v.Source!="")where.Add("containsRu(source,"+A(v.Source)+")");
        if(v.Tag!="")where.Add("containsRu(tags,"+A(v.Tag)+")");
        static string Phrase(string term)=>"\""+term.Replace("\"","\"\"")+"\"";
        var match=new List<string>();
        foreach(var term in Terms(query)){
            var alt=Flip(term);
            if(term.EnumerateRunes().Count()>=3)match.Add(term==alt?Phrase(term):"("+Phrase(term)+" OR "+Phrase(alt)+")");
            else where.Add("(instr(item.idx,"+A(term)+") OR instr(item.idx,"+A(alt)+"))");
        }
        if(match.Count>0&&limit is >0 and <=96&&offset==0&&v.Sort=="Копирование"&&v.Reverse&&!v.Extra&&section=="История"&&v.Kind=="Все"){
            // For a frequent term, check a bounded prefix in recency order first.
            // Avoid sorting a million matching rowids when the first page is already complete.
            var words=Terms(query);
            var quick=new List<Fragment>();
            using(var recent=Cmd("SELECT "+Fields+",idx FROM item WHERE trash=0 ORDER BY pin DESC,rank DESC,id DESC LIMIT 112"))
            using(var rows=recent.ExecuteReader())while(rows.Read()){
                cancel.ThrowIfCancellationRequested();
                var text=rows.GetString(29);
                if(words.All(term=>text.Contains(term)||text.Contains(Flip(term)))){
                    var row=Read(rows);if(row.Due==0||row.Due>Clock())quick.Add(row);
                    if(quick.Count==limit)return quick;
                }
            }
        }
        if(match.Count>0)where.Add("find MATCH "+A(string.Join(" AND ",match)));
        var col=v.Sort switch{"Последняя вставка"=>"used","Частота"=>"uses","Размер"=>"bytes","Алфавит"=>"label","Тип"=>"kind","Источник"=>"source","Вручную"=>"manual",_=>"rank"};
        var dir=v.Reverse?" DESC":" ASC";
        var order=(col=="rank"?"pin DESC,":"")+col+dir+",id"+dir;
        string from=match.Count==0?"item":"find CROSS JOIN item ON item.id=find.rowid";
        string sql="SELECT "+(ids!=null?"id":Fields.Replace(",rank,",",item.rank,"))+" FROM "+from+" WHERE "+string.Join(" AND ",where)+" ORDER BY "+order.Replace("rank","item.rank")+" LIMIT "+limit+" OFFSET "+offset;
        using var cmd=Cmd(sql,args.ToArray());
        cancel.ThrowIfCancellationRequested();
        using var registration=cancel.Register(()=>SQLitePCL.raw.sqlite3_interrupt(db!.Handle));
        using var r=cmd.ExecuteReader();var list=new List<Fragment>();
        while(r.Read()){cancel.ThrowIfCancellationRequested();if(ids!=null)ids.Add(r.GetInt64(0));else list.Add(Read(r));}
        return list;
    }

    public long Revision=>Scalar("SELECT total_changes()");
    public Cleanup Policy(ClipPolicy p,bool forecast,bool onlyNew=false,ClipPolicy? previous=null,Cleanup? approved=null)=>Atom(()=>{
        if(onlyNew){
            if(!forecast){
                long id=Scalar("INSERT INTO saved_policy(policy) VALUES(@p0) RETURNING id",Pack(previous??new()));
                Exec("UPDATE item SET frozen=@p0 WHERE frozen=0",id);
            }
            return new Cleanup(0,0,false).Verify(approved);
        }
        // A time-only forecast needs neither the text nor a trial deletion of the FTS index.
        bool readOnly=forecast&&p.Count==0&&p.Bytes==0;
        if(!readOnly)Exec("DELETE FROM saved_policy");
        long start=0,reviewed=0,guarded=0,expired=0,bytes=0,next=0,now=Clock();
        using var update=Cmd("UPDATE item SET guard=@p0,due=@p1,reason=@p2,frozen=0 WHERE id=@p3",false,0L,"",0L);
        while(true){
            var batch=new List<Fragment>();
            using(var cmd=Cmd("SELECT id,kind,own,auto,last,pin,star,groupset,bytes FROM item WHERE id>@p0 ORDER BY id LIMIT 512",start))
            using(var r=cmd.ExecuteReader())while(r.Read())batch.Add(new(){
                Id=r.GetInt64(0),Kind=r.GetString(1),Own=Unpack<Lease>(r.GetString(2)),Auto=Unpack<Lease>(r.GetString(3)),
                Last=r.GetInt64(4),Pin=r.GetBoolean(5),Star=r.GetBoolean(6),Groups=Unpack<List<string>>(r.GetString(7))!,Bytes=r.GetInt64(8)
            });
            if(batch.Count==0)break;
            foreach(var c in batch){
                p.Resolve(c,describe:!readOnly);start=c.Id;reviewed++;if(c.Guard)guarded++;
                if(readOnly){
                    if(c.Due>0&&c.Due<=now){expired++;bytes+=c.Bytes;}
                    else if(c.Due>0&&(next==0||c.Due<next))next=c.Due;
                    continue;
                }
                update.Parameters[0].Value=c.Guard;update.Parameters[1].Value=c.Due;
                update.Parameters[2].Value=c.Reason;update.Parameters[3].Value=c.Id;
                update.ExecuteNonQuery();
            }
        }
        if(readOnly)return new Cleanup(expired,bytes,false,reviewed,guarded,next);
        return (Sweep(p) with{Reviewed=reviewed,Protected=guarded,NextDue=Next()}).Verify(approved);
    },forecast);
    public long Next()=>Scalar("SELECT min(due) FROM item WHERE due>0");
    public Cleanup Clean(ClipPolicy p)=>LastClean=Atom(()=>Sweep(p));
    Cleanup Sweep(ClipPolicy p)
    {
        long now=Clock(),bytes=0,n=0;
        bool blocked=false;
        using(var cmd=Cmd("SELECT count(*),coalesce(sum(bytes),0) FROM item WHERE due>0 AND due<=@p0",now))
        using(var r=cmd.ExecuteReader()){r.Read();n=r.GetInt64(0);bytes=r.GetInt64(1);}
        if(n!=0)Exec("DELETE FROM item WHERE due>0 AND due<=@p0",now);
        if(p.Count>0||p.Bytes>0){
            long total=Scalar("SELECT count(*) FROM item WHERE frozen=0"),size=p.Bytes>0?Scalar("SELECT sum(bytes) FROM item WHERE frozen=0"):0;
            bool Full()=>p.Count>0&&total>p.Count||p.Bytes>0&&size>p.Bytes;
            if(Full()){
                var victims=new List<long>();
                using(var cmd=Cmd("SELECT id,bytes FROM item WHERE guard=0 AND frozen=0 ORDER BY last,id"))
                using(var r=cmd.ExecuteReader())while(Full()&&r.Read()){
                    victims.Add(r.GetInt64(0));total--;size-=r.GetInt64(1);bytes+=r.GetInt64(1);n++;
                }
                foreach(long id in victims)Exec("DELETE FROM item WHERE id=@p0",id);
                blocked=Full();
            }
        }
        if(n>0)Orphans();
        return new Cleanup(n,bytes,blocked);
    }
    void Orphans()=>Exec("DELETE FROM image WHERE NOT EXISTS(SELECT 1 FROM item WHERE asset=image.hash)");
    public long Clear(long[]? selection=null,long since=0,bool trash=false)=>Atom(()=>{
        var start=Scalar("SELECT count(*) FROM item");
        if(selection!=null){foreach(var id in selection)Exec("DELETE FROM item WHERE id=@p0",id);}
        else Exec("DELETE FROM item WHERE last>=@p0"+(trash?" AND trash=1":""),since);
        Orphans();return start-Scalar("SELECT count(*) FROM item");
    });
    public string Statistics()
    {
        using var c=Cmd("SELECT kind,count(*),sum(bytes),sum(guard) FROM item GROUP BY kind ORDER BY 2 DESC");
        using var r=c.ExecuteReader();var b=new StringBuilder();long n=0,size=0,keep=0;
        while(r.Read()){
            n+=r.GetInt64(1);size+=r.GetInt64(2);keep+=r.GetInt64(3);
            b.AppendLine($"{r.GetString(0)}    {r.GetInt64(1):N0}   ·   {Fragment.Size(r.GetInt64(2))}");
        }
        r.Close();long next=Next();
        return $"{n:N0} записей   ·   {Fragment.Size(size)}\nЗащищено от очистки — {keep:N0}\n\n"+b+
            $"\nБаза на диске — {Fragment.Size(new FileInfo(FileName).Length)}\nМиниатюры хранятся только в памяти.\n"+
            (next==0?"Удаление по сроку не запланировано":$"Ближайшая очистка — {Fragment.Date(next):g} · {Scalar("SELECT count(*) FROM item WHERE due=@p0",next)} зап.");
    }
    public string Backup(string folder,ClipPrefs prefs,int keepDays)
    {
        Directory.CreateDirectory(folder);
        string file=Path.Combine(folder,"Буфер-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-ffff")+".zclip");
        using(var dest=Connect(file+".tmp",secret)){
            db!.BackupDatabase(dest);
            using var q=dest.CreateCommand();
            q.CommandText="PRAGMA journal_mode=DELETE;CREATE TABLE vaultmeta(data TEXT);INSERT INTO vaultmeta VALUES(@p)";
            q.Parameters.AddWithValue("@p",Pack(prefs.Albums));q.ExecuteNonQuery();
        }
        File.Copy(KeyFile,file+".key"); File.Move(file+".tmp",file);
        if(keepDays>0)foreach(var old in Directory.EnumerateFiles(folder,"Буфер-*.zclip")){
            if(!Regex.IsMatch(Path.GetFileName(old),@"^Буфер-\d{8}-\d{6}-\d{4}\.zclip$")||!File.Exists(old+".key")||
                (DateTime.UtcNow-File.GetLastWriteTimeUtc(old)).TotalDays<keepDays)continue;
            try{if(!CryptographicOperations.FixedTimeEquals(ClipSecret.Load(old+".key"),Convert.FromHexString(secret)))continue;}
            catch(CryptographicException){continue;}
            File.Delete(old);File.Delete(old+".key");
        }
        return file;
    }
    public List<string> Restore(string file,ClipPolicy policy)
    {
        string key=Convert.ToHexString(ClipSecret.Load(file+".key"));
        using var src=Connect(file,key,true);
        using var q=src.CreateCommand();
        q.CommandText="PRAGMA integrity_check";if((string?)q.ExecuteScalar()!="ok")throw new InvalidDataException();
        q.CommandText="SELECT data FROM vaultmeta";var albums=Unpack<List<string>>((string)q.ExecuteScalar()!)!;
        Exec("ATTACH DATABASE @p0 AS saved KEY @p1",file,key);
        try{
            Atom(()=>{
                Exec("DELETE FROM item;DELETE FROM image;DELETE FROM saved_policy;INSERT INTO saved_policy SELECT * FROM saved.saved_policy;INSERT INTO image SELECT * FROM saved.image;INSERT INTO item SELECT * FROM saved.item WHERE due=0 OR due>@p0",Clock());
                Sweep(policy);Orphans();return true;
            });
        }finally{Exec("DETACH DATABASE saved");}
        return albums;
    }
    public void Dispose(){db?.Dispose();db=null;}
}
