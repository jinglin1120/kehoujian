using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Windows.Shapes;
using Path=System.IO.Path;

[assembly: AssemblyTitle("课后笺")]
[assembly: AssemblyDescription("课程记录、作业提醒和周报")]
[assembly: AssemblyVersion("1.2.0.0")]
namespace ClassLog {
    public class Program {
        [STAThread] public static int Main(string[] args) {
            bool gui=args.Length==0 || args[0]=="--startup";
            try {
                Data.Init();
                if(!gui) {
                    if(args[0]=="--report" && args.Length<=2) Data.Report(args.Length>1?Data.Parse(args[1]):Data.Today);
                    else if((args[0]=="--add"||args[0]=="--edit") && args.Length==2)Data.Import(args[1],args[0]=="--edit");
                    else throw new ArgumentException("支持 --report [yyyy-MM-dd]、--add file.json、--edit file.json。");
                    return 0;
                }
                bool created;
                using(var notify=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\Kehoujian_Show_202612",out created)) {
                    if(!created){notify.Set();return 0;}
                    var app=new Application();
                    var ui=new Editor();
                    ui.EnableReminders();
                    if(args.Length==1 && args[0]=="--startup")ui.RemindAtLogin();
                    var handle=ThreadPool.RegisterWaitForSingleObject(notify,delegate(object source,bool timeout){
                        ui.Win.Dispatcher.BeginInvoke((Action)delegate{
                            if(ui.Win.WindowState==WindowState.Minimized)ui.Win.WindowState=WindowState.Normal;
                            ui.Win.Show();ui.Win.Activate();ui.Refresh();
                        });
                    },null,Timeout.Infinite,false);
                    try {return app.Run(ui.Win);} finally{handle.Unregister(null);}
                }
            }catch(Exception ex) {
                try{File.WriteAllText(Path.Combine(Data.Root,"运行错误.log"),DateTime.Now.ToString("s")+" "+ex,Encoding.UTF8);}catch{}
                if(gui)MessageBox.Show("无法打开课后笺。\n"+ex.Message,"课后笺",MessageBoxButton.OK,MessageBoxImage.Warning);
                return 2;
            }
        }
    }
    public partial class Editor {
        public Window Win;
        DateTime week, today;
        Lesson course;
        List<Entry> entries;
        Entry current;
        string slot;
        bool loading,changed;
        readonly DispatcherTimer saveTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(550)};
        readonly DispatcherTimer watchTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(20)};
        DateTime lastWrite;
        readonly Dictionary<Lesson,Button> rows=new Dictionary<Lesson,Button>();
        readonly Dictionary<Lesson,Ellipse> dots=new Dictionary<Lesson,Ellipse>();
        List<Entry> pending=new List<Entry>();
        bool unreadable;
        T Find<T>(string name) where T:FrameworkElement {return (T)Win.FindName(name);}
        Button Btn(string name){return Find<Button>(name);}
        TextBlock Txt(string name){return Find<TextBlock>(name);}
        TextBox Box(string name){return Find<TextBox>(name);}
        DatePicker When {get{return Find<DatePicker>("DueOn");}}
        CheckBox Done {get{return Find<CheckBox>("Done");}}
        static Brush Color(string code){return (Brush)new BrushConverter().ConvertFromString(code);}
        void Listen(string name, Action click) {
            Btn(name).Click+=(s,e)=>{try{click();}catch(Exception err){Warn(err.Message);}};
        }
        void Warn(string message){MessageBox.Show(Win,message,"课后笺",MessageBoxButton.OK,MessageBoxImage.Warning);}
        public Editor() {
            Win=(Window)XamlReader.Parse(Data.Resource("Main.xaml"));
            var area=SystemParameters.WorkArea;
            Win.Width=Math.Min(area.Width-12,Win.Width);Win.Height=Math.Min(area.Height-12,Win.Height);
            if(area.Height<625||area.Width<900)Win.WindowState=WindowState.Maximized;
            foreach(var key in new[]{"Notes","Task","Due"})Box(key).TextChanged+=(s,e)=>Dirty();
            When.SelectedDateChanged+=(s,e)=>Dirty();
            When.DateValidationError+=(s,e)=>{e.ThrowException=false;Warn("到期日没有保存，请用日历选择有效日期。");};
            Done.Checked+=(s,e)=>Dirty();Done.Unchecked+=(s,e)=>Dirty();
            saveTimer.Tick+=(s,e)=>{saveTimer.Stop();Flush(false);};
            watchTimer.Tick+=(s,e)=>Refresh();
            Win.Activated+=(s,e)=>Refresh();
            Win.Closing+=(s,e)=>{
                if(!SavePlanner(true)){e.Cancel=true;return;}
                if(tray!=null && !quitting){
                    if(Flush(true))Win.Hide();
                    e.Cancel=true;return;
                }
                if(!Flush(true)){
                    if(MessageBox.Show(Win,"还有未保存的内容。确定放弃这些更改并关闭吗？","课后笺",
                        MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)e.Cancel=true;
                }
            };
            Win.Closed+=(s,e)=>{saveTimer.Stop();watchTimer.Stop();StopReminders();};
            Listen("BackWeek",()=>GoWeek(week.AddDays(-7),course));
            Listen("NextWeek",()=>GoWeek(week.AddDays(7),course));
            Listen("ThisWeek",()=>GoWeek(Data.Today,Closest()));
            Listen("Pair",()=>Switch(course.Pair()));
            Listen("First",()=>Switch(course.First.ToString()));
            Listen("Second",()=>Switch((course.First+1).ToString()));
            Listen("PrevEntry",()=>Move(-1));Listen("NextEntry",()=>Move(1));
            Listen("NewEntry",()=>{if(Flush(true)){View(slot,null,true);Box("Notes").Focus();}});
            Listen("NextClass",()=>Choose(Data.Lessons[(Data.Lessons.IndexOf(course)+1)%Data.Lessons.Count]));
            Listen("Preview",()=>{if(Flush(true))Open(Data.Report(week));});
            Listen("Archive",()=>Open(Data.Reports));
            Listen("TodayTasks",ShowDue);
            Listen("BoardTab",()=>ShowBoard(true));
            Listen("EditorTab",()=>ShowBoard(false));
            Listen("CheckView",()=>{if(Flush(true))ShowParts(!checking);});
            Listen("Scan",()=>ShowScan(null));
            ScanDialog.HookInput(Win,ShowScan);
            today=Data.Today;
            GoWeek(today,Closest());
            Win.Loaded+=(s,e)=>{if(!boardOpen)rows[course].BringIntoView();};
            watchTimer.Start();
        }
        static void Open(string path){Process.Start(new ProcessStartInfo(path){UseShellExecute=true});}
        Lesson Closest() {
            int day=(int)(Data.Today-Data.Monday(Data.Today)).TotalDays+1;
            var now=DateTime.UtcNow.AddHours(8).ToString("HH:mm");
            var lessons=Data.Lessons.Where(l=>l.Day==day).ToList();
            return lessons.FirstOrDefault(l=>String.CompareOrdinal(l.Time().Substring(8),now)>=0)
                ??lessons.LastOrDefault()??Data.Lessons.First();
        }
        void SetStatus(string text,bool error=false) {
            Txt("Saved").Text=text;Txt("Saved").ToolTip=text;
            Txt("Saved").Foreground=Color(error?"#B24D25":"#29745F");
        }
        void Dirty() {
            if(loading || current==null)return;
            changed=true;
            SetStatus("正在保存…");
            saveTimer.Stop();saveTimer.Start();
        }
        bool Flush(bool dialog) {
            if(loading || !changed || current==null)return true;
            saveTimer.Stop();
            var e=current.Clone();
            e.Notes=Box("Notes").Text;e.Task=Box("Task").Text;e.Due=Box("Due").Text;
            e.DueOn=When.SelectedDate.HasValue?Data.Iso(When.SelectedDate.Value):"";
            e.Done=Done.IsChecked==true;
            if(current.Due!=e.Due || (current.Empty()&&!e.Empty()))e.RecordedOn=Data.Iso(Data.Today);
            if(e.Empty() && e.Done){
                loading=true;Done.IsChecked=false;loading=false;e.Done=false;
            }
            try {
                entries=Data.Save(current,e);current=e;changed=false;
                lastWrite=File.GetLastWriteTimeUtc(Data.ForWeek(week));
                SetStatus(e.Empty()?"填写后自动保存到本机":"已保存到本机");
                UpdateMarkers();UpdateDue();
                return true;
            }catch(Exception err){
                SetStatus("未能保存 · "+err.Message,true);
                if(dialog)Warn("未能保存。\n"+err.Message);
                return false;
            }
        }
        public void Refresh() {
            if(current==null||loading||changed)return;
            try {
                if(today!=Data.Today) {
                    if(week==Data.Monday(today) && Data.Monday(today)!=Data.Monday(Data.Today)){
                        GoWeek(Data.Today,Closest());
                    }
                    today=Data.Today;BuildList();UpdateMarkers();RenderBoard();
                }
                DateTime modified=File.GetLastWriteTimeUtc(Data.ForWeek(week));
                if(modified!=lastWrite) {
                    entries=Data.Load(week);lastWrite=modified;
                    var match=entries.FirstOrDefault(e=>e.Id==current.Id);
                    if(match!=null)View(match.Period,match);
                    else Choose(course);
                    RenderBoard();
                }
                UpdateDue();
            }catch(Exception err){SetStatus("刷新失败 · "+err.Message,true);}
        }
        void GoWeek(DateTime d, Lesson lesson) {
            if(!Flush(true)||!SavePlanner(true))return;
            var newWeek=Data.Monday(d);
            var data=Data.Load(newWeek);
            var newPlan=Planner.Load(newWeek);
            lastWrite=File.GetLastWriteTimeUtc(Data.ForWeek(newWeek));
            if(week!=newWeek){quickDrafts.Clear();quickChoices.Clear();Find<ScrollViewer>("BoardScroll").ScrollToTop();}
            week=newWeek;entries=data;planner=newPlan;
            var end=week.AddDays(6);
            Txt("WeekTitle").Text=week.ToString("yyyy.MM.dd")+"  –  "+end.ToString(week.Year==end.Year?"MM.dd":"yyyy.MM.dd");
            BuildList();Choose(lesson);UpdateDue();ShowBoard(boardOpen);
        }
        void BuildList() {
            var list=Find<StackPanel>("CourseList");
            list.Children.Clear();rows.Clear();dots.Clear();
            int day=0;
            foreach(var l in Data.Lessons) {
                if(l.Day!=day) {
                    day=l.Day;
                    DateTime dt=week.AddDays(day-1);
                    bool now=dt==Data.Today;
                    var header=new TextBlock{Text=Data.Weekday(dt)+"    "+dt.ToString("MM.dd")+(now?"   今天":""),
                        FontSize=12,Foreground=Color(now?"#B85A2E":"#698076"),FontWeight=FontWeights.DemiBold,
                        Margin=new Thickness(10,6,0,4)};
                    list.Children.Add(header);
                }
                var btn=new Button{HorizontalContentAlignment=HorizontalAlignment.Stretch,
                    Padding=new Thickness(10,0,8,0),Height=31,Margin=new Thickness(0,1,0,0),
                    ToolTip=l.Course+"   "+l.Time()+"   "+l.Room};
                var grid=new Grid();
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(43)});
                grid.ColumnDefinitions.Add(new ColumnDefinition());
                grid.ColumnDefinitions.Add(new ColumnDefinition{Width=new GridLength(11)});
                var number=new TextBlock{Text=l.Pair(),FontSize=13,FontFamily=new FontFamily("Segoe UI"),
                    Opacity=0.88,VerticalAlignment=VerticalAlignment.Center};
                var title=new TextBlock{Text=l.Course,FontSize=14,VerticalAlignment=VerticalAlignment.Center,
                    TextTrimming=TextTrimming.CharacterEllipsis};
                var dot=new Ellipse{Width=6,Height=6,VerticalAlignment=VerticalAlignment.Center};
                Grid.SetColumn(title,1);Grid.SetColumn(dot,2);
                grid.Children.Add(number);grid.Children.Add(title);grid.Children.Add(dot);btn.Content=grid;
                var selected=l;
                btn.Click+=(s,e)=>Choose(selected);
                btn.MouseEnter+=(s,e)=>{if(selected!=course)btn.Background=Color("#E9F3EE");};
                btn.MouseLeave+=(s,e)=>{if(selected!=course)btn.Background=Brushes.Transparent;};
                rows.Add(l,btn);dots.Add(l,dot);list.Children.Add(btn);
            }
        }
        IEnumerable<Entry> ForCourse(){return entries.Where(e=>e.Course==course.Course);}
        List<Entry> InSlot(){return ForCourse().Where(e=>e.Period==slot).ToList();}
        void Choose(Lesson lesson) {
            if(!Flush(true))return;
            course=lesson;
            Txt("CourseTitle").Text=course.Course;
            Txt("CourseTitle").ToolTip=course.Course;
            DateTime dt=week.AddDays(course.Day-1);
            Txt("CourseDetail").Text=dt.ToString("M 月 d 日")+"  "+Data.Weekday(dt)+"     ·     "+course.Time()+"     ·     "+course.Room;
            var entry=ForCourse().FirstOrDefault(e=>e.Period==course.Pair())??ForCourse().FirstOrDefault();
            View(entry==null?course.Pair():entry.Period,entry);
            rows[course].BringIntoView();
        }
        void Switch(string section) {if(Flush(true))View(section,null);}
        void Move(int change) {
            if(!Flush(true))return;
            var list=InSlot();int n=list.FindIndex(e=>e.Id==current.Id);if(n<0)n=list.Count;
            if(n+change>=0&&n+change<list.Count)View(slot,list[n+change]);
        }
        void View(string section,Entry item,bool blank=false) {
            slot=section;
            if(item==null&&!blank)item=InSlot().FirstOrDefault();
            current=item!=null?item.Clone():new Entry{Course=course.Course,Date=Data.Iso(week.AddDays(course.Day-1)),Period=slot};
            loading=true;
            try{
                Box("Notes").Text=current.Notes??"";Box("Task").Text=current.Task??"";Box("Due").Text=current.Due??"";
                Done.IsChecked=current.Done;
                When.SelectedDate=String.IsNullOrEmpty(current.DueOn)?(DateTime?)null:Data.Parse(current.DueOn);
                changed=false;
                SetStatus(current.Empty()?"填写后自动保存到本机":"已保存到本机");
                ShowParts(false);
                UpdateMarkers();
            }finally{loading=false;}
        }
        void UpdateMarkers() {
            int count=0;
            foreach(var l in Data.Lessons) {
                bool used=entries.Any(e=>e.Course==l.Course);
                bool active=course==l;
                if(used)count++;
                rows[l].Background=active?Color("#DFF1E9"):Brushes.Transparent;
                rows[l].Foreground=Color(active?"#0F604C":"#29483F");
                rows[l].FontWeight=active?FontWeights.DemiBold:FontWeights.Normal;
                dots[l].Fill=used?Color("#168666"):Brushes.Transparent;
            }
            Txt("Progress").Text="已记 "+count+" / "+Data.Lessons.Count+" 门";
            string[] keys={"Pair","First","Second"};
            string[] values={course.Pair(),course.First.ToString(),(course.First+1).ToString()};
            for(int i=0;i<keys.Length;i++){
                var btn=Btn(keys[i]);string value=values[i];bool active=slot==value;
                btn.Content=(i==0?"两节合记":"第 "+value+" 节")+(ForCourse().Any(e=>e.Period==value)?" •":"");
                btn.Background=active?Color("#216D58"):Brushes.Transparent;
                btn.Foreground=active?Brushes.White:Color("#466A5D");
            }
            var group=InSlot();int idx=group.FindIndex(e=>e.Id==current.Id), total=group.Count;
            if(idx<0)idx=total++;
            Txt("EntryIndex").Text=(idx+1)+" / "+total;
            Btn("PrevEntry").IsEnabled=idx>0;Btn("NextEntry").IsEnabled=idx<total-1;
            Btn("NewEntry").IsEnabled=!current.Empty();
            int totalParts=current.Parts().Length;
            Btn("CheckView").Content=checking?"编辑文字":totalParts==0?"逐项核对":
                "逐项核对  "+current.Keys().Count(current.Complete)+" / "+totalParts;
            if(checking)ShowParts(true);
            Btn("NextClass").Content=course==Data.Lessons.Last()?"回到首课  ↑":"下一门课  →";
        }
    }
}
