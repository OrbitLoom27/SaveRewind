using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Web.Script.Serialization;

namespace SaveRewind {
    public class Game {
        public string Name {get;set;}
        public string Source {get;set;}
        public bool Single {get;set;}
        [ScriptIgnore] public string Folder {get;set;}
        public string Kind { get { return Single ? "单个文件" : "存档文件夹"; } }
    }
    public class VersionInfo {
        public string Id {get;set;}
        public string Source {get;set;}
        public string Note {get;set;}
        public long Time {get;set;}
        public long Size {get;set;}
        public int Count {get;set;}
        public string Digest {get;set;}
        public bool Safety {get;set;}
        [ScriptIgnore] public string Date { get { return new DateTime(Time,DateTimeKind.Utc).ToLocalTime().ToString("yyyy-MM-dd  HH:mm:ss"); } }
        [ScriptIgnore] public string Details { get { return Count+" 个文件    ·    "+Storage.Format(Size); } }
        [ScriptIgnore] public string Badge { get { return Safety?"还原前":"手动"; } }
    }

    public class Storage {
        public readonly string Root;
        public Storage(string root) { Root=Full(root); }
        static string Full(string path) { return Path.GetFullPath(path).TrimEnd('\\'); }
        static bool Equal(string a,string b) { return String.Equals(a,b,StringComparison.OrdinalIgnoreCase); }
        static bool Inside(string a,string b) { return Equal(a,b) || a.StartsWith(b+"\\",StringComparison.OrdinalIgnoreCase); }
        static void Check(bool ok,string text) { if(!ok) throw new IOException(text); }
        static string Key() { return Guid.NewGuid().ToString("N"); }
        static void Write(string path,object value) {
            File.WriteAllText(path,new JavaScriptSerializer().Serialize(value),new UTF8Encoding(false));
        }
        static T Read<T>(string path) { return new JavaScriptSerializer().Deserialize<T>(File.ReadAllText(path)); }
        public static string Format(long size) {
            string[] units={"B","KB","MB","GB","TB"};
            double v=size; int i=0;
            while(v>=1024 && i<units.Length-1) { v/=1024; i++; }
            return v.ToString("0.##")+" "+units[i];
        }
        static void Plain(string path) {
            Check((File.GetAttributes(path)&FileAttributes.ReparsePoint)==0,"不处理符号链接、目录联接或云端占位文件，请使用本地存档。");
        }
        static void Parents(string path) {
            for(string p=path;!String.IsNullOrEmpty(p);p=Path.GetDirectoryName(p))
                if(Directory.Exists(p)||File.Exists(p)) Plain(p);
        }
        void Validate(Game g) {
            string s=Full(g.Source);
            Check(Equal(s,g.Source) && Path.IsPathRooted(s) && s.Length>3 && s[1]==':' && !s.Substring(2).Contains(":"),"请使用本地存档路径。");
            Check(!Inside(s,Root) && !Inside(Root,s),"存档与备份目录不能互相包含。");
            foreach(var k in new[]{Environment.SpecialFolder.Windows,Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.UserProfile,Environment.SpecialFolder.DesktopDirectory,Environment.SpecialFolder.MyDocuments,Environment.SpecialFolder.ApplicationData,Environment.SpecialFolder.LocalApplicationData,Environment.SpecialFolder.CommonApplicationData}) {
                string p=Environment.GetFolderPath(k);
                if(p.Length>0) Check(!Inside(p,s) && (k!=Environment.SpecialFolder.Windows || !Inside(s,p)),"请只选择游戏的具体存档目录或文件。");
            }
            Parents(s); Parents(Root);
            Check(!File.Exists(s)||g.Single,"原存档位置已变为文件。");
            Check(!Directory.Exists(s)||!g.Single,"原存档位置已变为文件夹。");
            Check(Equal(Path.GetDirectoryName(g.Folder),Root),"游戏配置位置无效。");
            Parents(g.Folder);
        }
        public Game Add(string name,string source) {
            var game=new Game{Name=name.Trim(),Source=Full(source),Single=File.Exists(source),Folder=Path.Combine(Root,Key())};
            Check(game.Name.Length>0 && game.Name.Length<=60,"请填写游戏名称，最多 60 个字。");
            Validate(game);
            Check(game.Single || Directory.Exists(game.Source),"找不到存档路径。");
            int skipped;
            foreach(Game other in Games(out skipped)) {
                Check(!Inside(game.Source,other.Source) && !Inside(other.Source,game.Source),"该存档路径与已添加的游戏重叠。");
            }
            Directory.CreateDirectory(game.Folder);
            Write(Path.Combine(game.Folder,"game.json"),game);
            return game;
        }
        public List<Game> Games(out int skipped) {
            var games=new List<Game>(); skipped=0;
            if(Directory.Exists(Root)) {
                Parents(Root);
                foreach(string d in Directory.GetDirectories(Root)) {
                    Guid guid;
                    if(!Guid.TryParseExact(Path.GetFileName(d),"N",out guid)) continue;
                    try {
                        Plain(d);
                        string meta=Path.Combine(d,"game.json"); Plain(meta);
                        Game g=Read<Game>(meta); g.Folder=d;
                        Check(!String.IsNullOrWhiteSpace(g.Name)&&!String.IsNullOrWhiteSpace(g.Source),"配置不完整。");
                        games.Add(g);
                    } catch(Exception) { skipped++; }
                }
            }
            return games.OrderBy(g=>g.Name).ToList();
        }
        static VersionInfo ReadInfo(Game g,string id) {
            Guid guid;
            Check(Guid.TryParseExact(id,"N",out guid),"版本编号无效。");
            string d=Path.Combine(g.Folder,id); Plain(d);
            string meta=Path.Combine(d,"version.json"); Plain(meta);
            VersionInfo v=Read<VersionInfo>(meta);
            Check(v.Id==id && Equal(v.Source,g.Source) && v.Digest!=null && v.Digest.Length==64 &&
                v.Time>0 && v.Time<=DateTime.MaxValue.Ticks && v.Count>0 && v.Size>=0,"版本信息异常。");
            return v;
        }
        public List<VersionInfo> Versions(Game g,out int skipped) {
            var versions=new List<VersionInfo>(); skipped=0;
            Parents(g.Folder);
            foreach(var d in Directory.GetDirectories(g.Folder)) {
                try { versions.Add(ReadInfo(g,Path.GetFileName(d))); } catch(Exception) { skipped++; }
            }
            return versions.OrderByDescending(v=>v.Time).ToList();
        }

        // File names come only from a local directory walk. Never interpret metadata as an extraction path.
        sealed class Tree {
            public string Digest;
            public int Count;
            public long Size;
            readonly StringBuilder rows=new StringBuilder();
            void FileEntry(string src,string name,string dest) {
                Plain(src);
                using(var input=new FileStream(src,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    if(dest!=null) {
                        using(var output=new FileStream(Path.Combine(dest,name),FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                            input.CopyTo(output);
                            output.Flush(true);
                        }
                        File.SetLastWriteTimeUtc(Path.Combine(dest,name),File.GetLastWriteTimeUtc(src));
                        input.Position=0;
                    }
                    using(var h=SHA256.Create()) rows.Append("F").Append(name).Append('|').AppendLine(BitConverter.ToString(h.ComputeHash(input)));
                    Size+=input.Length; Count++;
                }
            }
            void Walk(string root,string sub,string dest) {
                string current=Path.Combine(root,sub); Plain(current);
                foreach(string p in Directory.GetFileSystemEntries(current).OrderBy(s=>s,StringComparer.Ordinal)) {
                    Plain(p);
                    var name=Path.Combine(sub,Path.GetFileName(p));
                    if(Directory.Exists(p)) {
                        rows.Append("D").AppendLine(name);
                        if(dest!=null) Directory.CreateDirectory(Path.Combine(dest,name));
                        Walk(root,name,dest);
                    } else FileEntry(p,name,dest);
                }
            }
            public Tree(string source,bool single,string dest,string originalName=null) {
                if(dest!=null) {
                    Check(!Directory.Exists(dest) && !File.Exists(dest),"临时目录已存在。");
                    Directory.CreateDirectory(dest);
                }
                if(single) FileEntry(source,originalName??Path.GetFileName(source),dest);
                else Walk(source,"",dest);
                using(var h=SHA256.Create()) Digest=BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(rows.ToString()))).Replace("-","");
            }
        }
        static void Clean(string dir) {
            if(!Directory.Exists(dir)) return;
            Plain(dir);
            foreach(var p in Directory.GetFileSystemEntries(dir)) {
                Plain(p);
                if(Directory.Exists(p)) Clean(p);
                else File.Delete(p);
            }
            Directory.Delete(dir);
        }
        static void TryClean(string dir) { try { Clean(dir); } catch(IOException) {} catch(UnauthorizedAccessException) {} }
        public VersionInfo Backup(Game game,string note,bool safety=false) {
            Validate(game);
            string id=Key(),temp=Path.Combine(game.Folder,".tmp-"+id),data=Path.Combine(temp,"data");
            Check(Directory.Exists(game.Source)||File.Exists(game.Source),"找不到存档，未创建备份。");
            Directory.CreateDirectory(temp);
            try {
                Tree t=new Tree(game.Source,game.Single,data);
                Check(t.Count>0,"存档文件夹为空，未创建备份。");
                Check(new Tree(data,false,null).Digest==t.Digest && new Tree(game.Source,game.Single,null).Digest==t.Digest,"备份期间存档有变化或写入不完整，请退出游戏再试。");
                var v=new VersionInfo{Id=id,Source=game.Source,Time=DateTime.UtcNow.Ticks,Note=String.IsNullOrWhiteSpace(note)?"手动备份":note.Trim(),Size=t.Size,Count=t.Count,Digest=t.Digest,Safety=safety};
                Write(Path.Combine(temp,"version.json"),v);
                Directory.Move(temp,Path.Combine(game.Folder,id));
                return v;
            } finally { TryClean(temp); }
        }

        static void Move(string from,string to,bool single) {
            if(single) File.Move(from,to); else Directory.Move(from,to);
        }
#if TEST
        internal bool FailAfterMove;
#endif
        public string Restore(Game g,VersionInfo selected) {
            Validate(g);
            var v=ReadInfo(g,selected.Id);
            Check(selected.Digest==v.Digest && v.Time==selected.Time,"版本信息已变化，请重新选择。");
            string data=Path.Combine(g.Folder,v.Id,"data");
            Plain(data);
            var parent=Path.GetDirectoryName(g.Source);
            string temp=Path.Combine(parent,".sr-new-"+Key()),old=Path.Combine(parent,".sr-old-"+Key());
            string ready=g.Single?Path.Combine(temp,Path.GetFileName(g.Source)):temp;
            bool keepTemp=false;
            try {
                var copy=new Tree(data,false,temp);
                Check(copy.Digest==v.Digest && copy.Count==v.Count && copy.Size==v.Size &&
                    new Tree(temp,false,null).Digest==v.Digest,"该版本校验失败，已停止还原。");
                if(g.Single) Check(copy.Count==1 && File.Exists(ready),"单文件备份与目标不一致。");
                bool exists=g.Single?File.Exists(g.Source):Directory.Exists(g.Source);
                bool empty=exists && !g.Single && !Directory.EnumerateFileSystemEntries(g.Source).Any();
                VersionInfo guard=exists&&!empty?Backup(g,"还原前自动备份",true):null;
                if(exists) Move(g.Source,old,g.Single);
                bool installed=false;
                try {
                    if(exists) {
                        var previous=new Tree(old,g.Single,null,g.Single?Path.GetFileName(g.Source):null);
                        Check(empty?!Directory.EnumerateFileSystemEntries(old).Any():previous.Digest==guard.Digest,"存档在还原时发生变化。");
                    }
                    Move(ready,g.Source,g.Single); installed=true;
#if TEST
                    if(FailAfterMove) throw new IOException("Simulated write failure");
#endif
                    Check(new Tree(g.Source,g.Single,null).Digest==v.Digest,"还原后校验失败。");
                } catch {
                    try {
                        if(installed) {
                            Move(g.Source,ready,g.Single);
                            keepTemp=true;
                            try { keepTemp=new Tree(temp,false,null).Digest!=v.Digest; } catch(Exception) {}
                        }
                        if(exists) Move(old,g.Source,g.Single);
                    } catch { keepTemp=true; throw new IOException("回滚未完成，请勿启动游戏。请检查原存档位置及临时路径："+old+"、"+temp); }
                    throw;
                }
                if(exists) {
                    try {
                        if(g.Single) File.Delete(old); else Clean(old);
                    } catch(Exception) { return "还原已完成，旧存档副本仍保留在 "+old; }
                }
                return guard==null?"已还原并校验。原位置没有存档文件。":"已还原并校验。还原前的进度已自动备份。";
            } finally { if(!keepTemp) TryClean(temp); }
        }
    }
}


