using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace SaveRewind {
    static class Tests {
        static void Assert(bool ok,string msg) {
            if(!ok) throw new Exception(msg);
            Console.WriteLine("PASS "+msg);
        }
        static void Blocked(Action a,string msg) {
            try{ a(); }catch(IOException){ Console.WriteLine("PASS "+msg); return; }
            throw new Exception("Expected rejection: "+msg);
        }
        static void Preview(Program program,string path) {
            var root=(FrameworkElement)program.View.Content;
            var size=new Size(920,601);
            root.Measure(size);root.Arrange(new Rect(size));root.UpdateLayout();
            var bmp=new RenderTargetBitmap(920,601,96,96,PixelFormats.Pbgra32);
            bmp.Render(root);
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bmp));
            using(var fs=File.Create(path)) png.Save(fs);
        }
        [STAThread]
        static int Main() {
            try { TestAll();return 0; }
            catch(Exception e) { Console.Error.WriteLine(e); return 1; }
        }
        static void TestAll() {
            var app=new Application();
            string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"test-"+Guid.NewGuid().ToString("N").Substring(0,8));
            string source=Path.Combine(root,"slot"),file=Path.Combine(source,"游戏.sav");
            Directory.CreateDirectory(Path.Combine(source,"profile","empty"));
            var store=new Storage(Path.Combine(root,"library"));
            var ui=new Program(store);
            ui.Load();
            Preview(ui,"bin/empty.png");
            var game=store.Add("星海远征",source);
            int n;
            Blocked(()=>store.Add("重叠路径",root),"protect library");
            Blocked(()=>store.Add("重复",source),"duplicate");
            Blocked(()=>store.Backup(game,"empty"),"empty folder");
            File.WriteAllText(file,"1");
            File.WriteAllText(Path.Combine(source,"profile","settings.json"),"{}");
            var first=store.Backup(game,"进入观测站之前");
            File.WriteAllText(file,"2");
            string later=Path.Combine(source,"extra.sav");
            File.WriteAllText(later,"new");
            var second=store.Backup(game,"第二章 · 星港");
            File.WriteAllText(file,"3");
            store.Restore(game,first);
            Assert(File.ReadAllText(file)=="1"&&!File.Exists(later)&&Directory.Exists(Path.Combine(source,"profile","empty")),"exact folder restore with nested directories");
            var guard=store.Versions(game,out n).First(v=>v.Safety);
            store.Restore(game,guard);
            Assert(File.ReadAllText(file)=="3"&&File.ReadAllText(later)=="new","recover from automatic backup");
            string bad=Path.Combine(game.Folder,second.Id,"data","extra.sav");
            File.WriteAllText(bad,"bad");
            Blocked(()=>store.Restore(game,second),"corrupt version");
            Assert(File.ReadAllText(file)=="3" && File.ReadAllText(later)=="new","unchanged after rejection");
            File.WriteAllText(bad,"new");
            Directory.Move(source,source+"-missing");
            store.Restore(game,first);
            Assert(File.ReadAllText(file)=="1","missing directory");
            using(File.Open(file,FileMode.Open,FileAccess.ReadWrite,FileShare.None))
                Blocked(()=>store.Restore(game,second),"locked current progress");
            Assert(File.ReadAllText(file)=="1","locked original remains");
            string single=Path.Combine(root,"slot 1.dat");
            File.WriteAllText(single,"S1");
            var only=store.Add("像素农场",single);
            var one=store.Backup(only,"第一年");
            File.WriteAllText(single,"S2");
            store.Restore(only,one);
            Assert(File.ReadAllText(single)=="S1","single file restore");
            var auto=store.Versions(only,out n).Single(v=>v.Safety);
            Assert(File.ReadAllText(Path.Combine(only.Folder,auto.Id,"data",Path.GetFileName(single)))=="S2","single file protection");
            File.Delete(single);
            store.Restore(only,auto);
            Assert(File.ReadAllText(single)=="S2","missing file recovery");
            Assert(store.Games(out n).Count==2 && n==0,"reload games");
            Assert(store.Versions(game,out n).Count==4 && n==0,"version count");
            store.FailAfterMove=true;
            Blocked(()=>store.Restore(game,second),"simulated interruption after folder replacement");
            Assert(File.ReadAllText(file)=="1" && !File.Exists(later),"folder rollback");
            Blocked(()=>store.Restore(only,one),"simulated interruption after file replacement");
            Assert(File.ReadAllText(single)=="S2","file rollback");
            store.FailAfterMove=false;
            Assert(!Directory.GetFileSystemEntries(root,".sr-*").Any(),"no staged files");
            ui.Load(game.Folder);
            ((TextBlock)ui.View.FindName("PathGame")).Text=@"D:\Games\StarVoyage\SaveData";
            ((ItemsControl)ui.View.FindName("History")).ItemsSource=new[]{
                Sample("进入观测站之前",0,false,4,4823449),Sample("还原前自动备份",2,true,4,4727772),
                Sample("第二章 · 星港",5,false,3,3962019),Sample("序章完成",9,false,3,3075231)};
            ((TextBlock)ui.View.FindName("Summary")).Text="4 个版本    ·    15.82 MB";
            Preview(ui,"bin/preview.png");
            Console.WriteLine("PASS UI render");
        }
        static VersionInfo Sample(string note,int hours,bool safety,int count,long size){
            return new VersionInfo{Note=note,Time=new DateTime(2026,12,12,17,35,12,DateTimeKind.Local).AddMinutes(-hours*63).ToUniversalTime().Ticks,Count=count,Size=size,Safety=safety};
        }
    }
}
