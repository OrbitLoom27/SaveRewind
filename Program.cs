using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Reflection;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using Microsoft.Win32;
using Forms=System.Windows.Forms;

namespace SaveRewind {
    class Program {
        public Window View;
        Storage store;
        bool busy;
        ListBox games;
        Game Current {get { return (Game)games.SelectedItem; }}
        T Get<T>(string id) where T:class { return (T)View.FindName(id); }
        TextBox Box(string name) {return Get<TextBox>(name);}
        TextBlock Label(string name) {return Get<TextBlock>(name);}
        void Show(string id,bool show) { Get<UIElement>(id).Visibility=show?Visibility.Visible:Visibility.Collapsed; }
        void Say(string s) {Label("Status").Text=s; Label("Status").ToolTip=s;}
        void Error(Exception e) {
            Say("未完成操作，请检查存档位置及文件权限。");
            MessageBox.Show(View,e.Message,"存档时光机",MessageBoxButton.OK,MessageBoxImage.Warning);
        }
        void On(string button,Action action) {
            Get<Button>(button).Click+=delegate {try{action();}catch(Exception e){Error(e);}};
        }
        public Program(Storage storage) {
            store=storage;
            using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream("ui")) View=(Window)XamlReader.Load(s);
            games=Get<ListBox>("Games");
            games.SelectionChanged+=delegate{try{History();}catch(Exception e){Error(e);}};
            Box("Note").TextChanged+=delegate {Show("Hint",Box("Note").Text.Length==0);};
            On("Add",()=>Edit(true)); On("Start",()=>Edit(true)); On("Cancel",()=>Edit(false));
            On("PickDir",delegate {
                using(var dialog=new Forms.FolderBrowserDialog{Description="选择游戏存档文件夹",ShowNewFolderButton=false}) {
                    if(dialog.ShowDialog(new Owner(View))==Forms.DialogResult.OK) Pick(dialog.SelectedPath);
                }
            });
            On("PickFile",delegate {
                var dialog=new OpenFileDialog{Title="选择游戏存档文件",Filter="所有文件|*.*"};
                if(dialog.ShowDialog(View)==true) Pick(dialog.FileName);
            });
            On("Confirm",delegate {
                string source=Environment.ExpandEnvironmentVariables(Box("Source").Text.Trim().Trim('"'));
                if(!Path.IsPathRooted(source)) throw new IOException("请选择存档或填写完整的本地路径。");
                var added=store.Add(Box("GameName").Text,source);
                Edit(false); Load(added.Folder);
            });
            On("Library",delegate {
                var folder=Current==null?store.Root:Current.Folder;
                Directory.CreateDirectory(folder);
                Open(folder);
            });
            On("Open",delegate { Open(Current.Single?Path.GetDirectoryName(Current.Source):Current.Source); });
            On("Refresh",History);
            On("Save",()=>Run(null));
            Get<ItemsControl>("History").AddHandler(Button.ClickEvent,new RoutedEventHandler((sender,e)=>{
                var b=e.OriginalSource as Button;
                if(b!=null && b.Tag is VersionInfo) Run((VersionInfo)b.Tag);
            }));
            View.Closing+=(s,e)=>{if(busy){e.Cancel=true;Say("正在处理文件，请完成后再关闭。");}};
            View.PreviewKeyDown+=(s,e)=>{if(e.Key==System.Windows.Input.Key.Escape && Get<Grid>("Editor").IsVisible) Edit(false);};
        }
        class Owner:Forms.IWin32Window {
            public IntPtr Handle {get;private set;}
            public Owner(Window w) {Handle=new System.Windows.Interop.WindowInteropHelper(w).Handle;}
        }
        static void Open(string folder) {
            if(!Directory.Exists(folder)) throw new IOException("目录不存在。");
            Process.Start("explorer.exe","\""+folder+"\"");
        }
        void Pick(string path) {
            Box("Source").Text=path;
            if(Box("GameName").Text.Trim().Length==0)
                Box("GameName").Text=File.Exists(path)?Path.GetFileNameWithoutExtension(path):Path.GetFileName(path);
        }
        void Edit(bool on) {
            if(on) { Box("GameName").Text=""; Box("Source").Text=""; }
            Get<Grid>("Home").IsEnabled=!on;
            Show("Editor",on);
            if(on) Get<Button>("PickDir").Focus();
        }
        public void Load(string select=null) {
            int skipped;
            var list=store.Games(out skipped);
            Label("GameCount").Text="我的游戏    "+list.Count;
            games.ItemsSource=list;
            games.SelectedItem=list.FirstOrDefault(g=>g.Folder==select)??list.FirstOrDefault();
            if(list.Count==0) History();
            if(skipped>0) Say("有 "+skipped+" 个游戏配置无法读取，请检查备份目录。");
        }
        void History() {
            Game game=Current;
            Show("Welcome",game==null); Show("Detail",game!=null);
            Box("Note").Text="";
            Get<ItemsControl>("History").ItemsSource=null;
            if(game==null) {Say("");return;}
            Label("TitleGame").Text=game.Name;
            Label("PathGame").ToolTip=Label("PathGame").Text=game.Source;
            int skipped;
            var list=store.Versions(game,out skipped);
            Get<ItemsControl>("History").ItemsSource=list;
            Show("NoVersions",list.Count==0);
            Label("Summary").Text=list.Count+" 个版本    ·    "+Storage.Format(list.Sum(v=>v.Size));
            Say(skipped>0?"有 "+skipped+" 个版本信息异常，已跳过。":"还原会替换所选存档，当前进度会先自动备份。");
        }
        async void Run(VersionInfo v) {
            if(busy||Current==null)return;
            var g=Current;
            string note=Box("Note").Text;
            if(v!=null && MessageBox.Show(View,"将「"+g.Name+"」还原到 "+v.Date+"\n"+v.Note+"\n\n"+g.Source+
                "\n\n"+(g.Single?"将覆盖这个存档文件。":"将替换整个存档文件夹，包括后来新增的文件。")+
                "现有进度会先自动备份。\n请退出游戏，等待云同步结束。确定还原吗？","确认还原",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes) return;
            busy=true;Get<Grid>("Home").IsEnabled=false;
            Say(v==null?"正在复制并校验存档…":"正在校验版本、保护当前进度并还原…");
            try {
                var result=await Task.Run(()=>{
                    if(v!=null) return store.Restore(g,v);
                    var info=store.Backup(g,note);
                    return "已备份并校验    ·    "+info.Details;
                });
                History();Say(result);
                if(result.Contains(".sr-old-")) MessageBox.Show(View,result,"存档时光机");
            } catch(Exception e) {try{History();}catch{} Error(e);}
            finally {busy=false;Get<Grid>("Home").IsEnabled=true;}
        }
        [STAThread]
        static void Main() {
            bool created;
            using(var mutex=new Mutex(true,@"Local\SaveRewind_v1",out created)) {
                if(!created){MessageBox.Show("存档时光机已经打开。");return;}
                try {
                    var app=new Application();
                    var store=new Storage(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SaveRewind","games"));
                    var ui=new Program(store);ui.Load();app.Run(ui.View);
                } catch(Exception e) {MessageBox.Show(e.GetBaseException().Message,"存档时光机");}
            }
        }
    }
}
