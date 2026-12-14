using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using System.Text.RegularExpressions;
namespace ClassLog {
    public sealed class PlanItem {
        public string Id {get;set;}
        public int Day {get;set;}
        public string Text {get;set;}
        public string Time {get;set;}
        public bool Finished {get;set;}
    }
    public sealed class Planner {
        public string Summary {get;set;}
        public List<PlanItem> Items {get;set;}
        public Planner(){Summary="";Items=new List<PlanItem>();}
        internal static string Location(DateTime monday) {
            return Path.Combine(Data.Records,"每周待办",Data.Iso(Data.Monday(monday))+".json");
        }
        public static Planner Load(DateTime w){
            var file=Location(w);
            if(!File.Exists(file))return new Planner();
            var plan=Data.Json.Deserialize<Planner>(File.ReadAllText(file));
            if(plan==null||plan.Items==null)throw new InvalidDataException("请检查待办文件 "+file);
            return plan;
        }
        public void Store(DateTime w){
            string path=Location(w);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            Data.Write(path,Data.Json.Serialize(this),true);
        }
    }
    public partial class Editor {
        bool boardOpen=true,checking,planDirty;
        Planner planner;
        readonly Dictionary<int,string> quickDrafts=new Dictionary<int,string>();
        readonly Dictionary<int,string> quickChoices=new Dictionary<int,string>();
        readonly DispatcherTimer planTimer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(550)};
        bool timerReady;
        static TextBlock Word(string value,double size,string color,bool bold=false){
            return new TextBlock{Text=value,FontSize=size,Foreground=Color(color),FontWeight=bold?FontWeights.DemiBold:FontWeights.Normal,
                VerticalAlignment=VerticalAlignment.Center,TextTrimming=TextTrimming.CharacterEllipsis};
        }
        static Button Link(object text,Action clicked,string hint=""){
            var button=new Button{Content=text,Background=Brushes.Transparent,Padding=new Thickness(3,1,3,1),ToolTip=hint==""?null:hint,
                VerticalAlignment=VerticalAlignment.Center,FontSize=13};
            button.Click+=(s,e)=>{try{clicked();}catch(Exception ex){MessageBox.Show(ex.Message,"课后笺");}};
            return button;
        }
        static void DockAt(DockPanel panel,UIElement item,Dock edge){DockPanel.SetDock(item,edge);panel.Children.Add(item);}
        internal bool SavePlanner(bool show) {
            if(!planDirty)return true;
            try{planner.Store(week);planDirty=false;planTimer.Stop();return true;}
            catch(Exception ex){
                Txt("WeeklyCount").Text="待办保存失败，请检查文件夹";
                if(show)Warn(ex.Message);return false;
            }
        }
        void ChangePlan(){
            planDirty=true;
            if(SavePlanner(true)){RenderBoard();CheckReminders();}
        }
        void ShowBoard(bool value) {
            if(!Flush(true)||!SavePlanner(true))return;
            boardOpen=value;
            Find<Grid>("EditorPane").Visibility=value?Visibility.Collapsed:Visibility.Visible;
            Find<ScrollViewer>("BoardScroll").Visibility=value?Visibility.Visible:Visibility.Collapsed;
            Btn("BoardTab").Background=value?Color("#F9E7E7"):Brushes.Transparent;
            Btn("BoardTab").Foreground=Color(value?"#A34349":"#68766E");
            Btn("EditorTab").Background=!value?Color("#DCEFE5"):Brushes.Transparent;
            Btn("EditorTab").Foreground=Color(!value?"#176651":"#68766E");
            Find<Grid>("Surface").Background=Win.Background=Color(value?"#F6F5F3":"#F1F5F2");
            if(value)RenderBoard();
            else {
                Txt("WeeklyCount").Text="换行、中文短语间的逗号或分号可分项，点击「逐项核对」勾选";
                rows[course].BringIntoView();
            }
        }
        void OpenEntry(Lesson lesson,Entry entry){
            ShowBoard(false);Choose(lesson);
            if(entry!=null)View(entry.Period,entry);else Box("Task").Focus();
        }
        void UpdateEntry(Entry old,Entry item) {
            try {
                entries=Data.Save(old,item);
                lastWrite=File.GetLastWriteTimeUtc(Data.ForWeek(week));
                if(current.Id==old.Id){
                    var same=entries.FirstOrDefault(e=>e.Id==old.Id);
                    bool was=checking;View(slot,same);
                    if(was)ShowParts(true);
                }else UpdateMarkers();
                UpdateDue();RenderBoard();
            }catch(Exception ex){Warn(ex.Message);Refresh();RenderBoard();}
        }
        void ShowParts(bool list) {
            checking=list;
            var panel=Find<StackPanel>("PartList");panel.Children.Clear();
            Find<ScrollViewer>("PartView").Visibility=list?Visibility.Visible:Visibility.Collapsed;
            Box("Task").Visibility=list?Visibility.Collapsed:Visibility.Visible;
            if(!list){
                Btn("CheckView").Content=current==null?"逐项核对":"逐项核对  "+current.Keys().Count(current.Complete)+" / "+current.Parts().Length;
                return;
            }
            Btn("CheckView").Content="编辑文字";
            if(current.Parts().Length==0)panel.Children.Add(Word("还没有作业。点击「编辑文字」添加，每行一项。",13,"#6A7972"));
            else FillParts(panel,current,course,false);
        }
        UIElement Line(string text,bool complete,Action<bool> tick,Action open,Action remove,bool timed=false) {
            var row=new DockPanel{Margin=new Thickness(1,1,0,1),MinHeight=24};
            var box=new CheckBox{IsChecked=complete,VerticalAlignment=VerticalAlignment.Center,Margin=new Thickness(0,0,6,0),
                Cursor=Cursors.Hand,ToolTip="勾选表示已完成。交给老师后请另标「已提交」。",
                LayoutTransform=new ScaleTransform(1.16,1.16)};
            box.Click+=(s,e)=>{try{tick(box.IsChecked==true);}catch(Exception ex){Warn(ex.Message);}};
            DockAt(row,box,Dock.Left);
            if(remove!=null)DockAt(row,Link(Word("×",17,"#AEA5A3"),remove,"删除这一项"),Dock.Right);
            bool strong=text.StartsWith("#");bool urgent=text.StartsWith("!")||text.StartsWith("！");
            string actual=strong||urgent?text.Substring(1):text;
            var words=Word(actual,14,complete?"#939995":(timed||urgent)?"#AC4246":"#333936",strong);
            words.TextWrapping=TextWrapping.Wrap;words.TextTrimming=TextTrimming.None;
            if(complete)words.TextDecorations=TextDecorations.Strikethrough;
            var edit=Link(words,open,"查看或修改");edit.HorizontalContentAlignment=HorizontalAlignment.Left;
            edit.Padding=new Thickness(0,1,1,1);
            row.Children.Add(edit);return row;
        }
        void FillParts(StackPanel stack,Entry entry,Lesson lesson,bool board) {
            var lines=entry.Parts();var keys=entry.Keys();
            for(int i=0;i<lines.Length;i++){
                int index=i;string key=keys[i];
                stack.Children.Add(Line(lines[i],entry.Complete(key),state=>UpdateEntry(entry,entry.Tick(key,state)),
                   ()=>{if(board)OpenEntry(lesson,entry);else ShowParts(false);},()=>{
                    if(!ConfirmRemove(lines[index]))return;
                    var copy=entry.Clone();
                    copy.Task=String.Join(Environment.NewLine,lines.Where((t,n)=>n!=index));
                    var oldMarks=keys.Where((t,n)=>n!=index).ToList();
                    copy.Checked=copy.Keys().Where((x,n)=>entry.Complete(oldMarks[n])).ToArray();
                    if(copy.Task==""){copy.Done=false;copy.Due="";copy.DueOn="";}
                    UpdateEntry(entry,copy);
                },DueToday(entry,Data.Today)));
            }
        }
        bool ConfirmRemove(string s){
            return MessageBox.Show(Win,"删除这一项？如果是最后一项，关联的截止时间也会移除。课堂笔记会保留。\n\n"+s,
                "课后笺",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)==MessageBoxResult.Yes;
        }
        void RenderBoard(){
            if(!boardOpen||planner==null)return;
            if(!timerReady){planTimer.Tick+=(s,e)=>{planTimer.Stop();SavePlanner(false);};timerReady=true;}
            var grid=Find<Grid>("WeekBoard");grid.Children.Clear();
            int total=0,finished=0;
            for(int day=1;day<=7;day++){
                DateTime date=week.AddDays(day-1);
                var local=entries.Where(e=>e.Date==Data.Iso(date)).ToList();
                var more=planner.Items.Where(p=>p.Day==day).OrderBy(p=>String.IsNullOrEmpty(p.Time)?"99":p.Time).ToList();
                int all=local.Sum(e=>e.Parts().Length)+more.Count;
                int done=local.Sum(e=>e.Keys().Count(e.Complete))+more.Count(p=>p.Finished);
                total+=all;finished+=done;
                var content=new DockPanel();
                var header=new DockPanel{Margin=new Thickness(0,0,0,4)};
                DockAt(header,Word(Data.Weekday(date),16,day>5?"#8A8582":"#282D2A",true),Dock.Left);
                DockAt(header,Word("  "+date.ToString("MM/dd",System.Globalization.CultureInfo.InvariantCulture),13,"#8C8985"),Dock.Left);
                DockAt(header,Word(done+" / "+all,13,all>0&&all==done?"#187052":"#817B77",true),Dock.Right);
                int d=day;
                var addEvent=Link("＋ 日程",()=>EditEvent(d,null),"添加定时提醒，提前 30 分钟弹窗");
                addEvent.HorizontalAlignment=HorizontalAlignment.Right;addEvent.Margin=new Thickness(0,0,10,0);addEvent.Foreground=Color("#A45255");
                header.Children.Add(addEvent);DockAt(content,header,Dock.Top);
                DockAt(content,QuickRow(d),Dock.Bottom);
                var tasks=new StackPanel{Margin=new Thickness(0,0,0,4)};
                foreach(var p in more){
                    var planned=p;
                    bool timed=!String.IsNullOrWhiteSpace(p.Time);
                    tasks.Children.Add(Line((timed?p.Time+"  ":"")+p.Text,p.Finished,b=>{planned.Finished=b;ChangePlan();},
                       ()=>EditEvent(d,planned),()=>{if(ConfirmRemove(planned.Text)){planner.Items.Remove(planned);ChangePlan();}},timed));
                }
                foreach(var lesson in Data.Lessons.Where(l=>l.Day==day)){
                    var scheduled=lesson;
                    var related=local.Where(e=>e.Course==lesson.Course).ToList();
                    if(related.Count==0){
                        var blank=Link(Word("＋  "+lesson.Pair()+" 节   "+lesson.Course,13,"#67766E"),()=>OpenEntry(scheduled,null),"打开课程记录");
                        blank.HorizontalContentAlignment=HorizontalAlignment.Left;blank.Padding=new Thickness(0,2,0,2);
                        tasks.Children.Add(blank);
                    }
                    foreach(var e in related) {
                        var entry=e;
                        var caption=new DockPanel{Margin=new Thickness(0,1,0,0)};
                        if(e.Parts().Any()){
                            bool allChecked=e.Keys().All(e.Complete);
                            var state=Link(Word(e.Done?"已交 ✓":allChecked?"待交 · 标已交":"标已交",12,e.Done?"#17725B":allChecked?"#B25050":"#858B87"),
                              ()=>{var copy=entry.Clone();copy.Done=!entry.Done;UpdateEntry(entry,copy);},"切换提交状态，已交的作业不再提醒");
                            DockAt(caption,state,Dock.Right);
                        }
                        var title=Link(Word(e.Period+" 节  "+lesson.Course,12,"#41705D",true),()=>OpenEntry(scheduled,entry),lesson.Course+" · 查看记录");
                        title.HorizontalContentAlignment=HorizontalAlignment.Left;title.Padding=new Thickness(0,2,3,2);
                        caption.Children.Add(title);tasks.Children.Add(caption);
                        if(!String.IsNullOrWhiteSpace(e.Notes)){
                            var note=Link(Word("│ "+e.Notes.Replace("\r","").Replace("\n","  "),13,"#75716F"),()=>OpenEntry(scheduled,entry),e.Notes);
                            note.HorizontalContentAlignment=HorizontalAlignment.Left;tasks.Children.Add(note);
                        }
                        FillParts(tasks,entry,lesson,true);
                        if(!String.IsNullOrWhiteSpace(e.Deadline())){
                            var due=Link(Word("截止  "+e.Deadline(),12,e.Done?"#949997":"#B15150"),()=>OpenEntry(scheduled,entry),e.Deadline());
                            due.HorizontalContentAlignment=HorizontalAlignment.Left;tasks.Children.Add(due);
                        }
                    }
                }
                content.Children.Add(tasks);
                AddCard(grid,day-1,content,date==Data.Today,1);
            }
            Txt("WeeklyCount").Text="已完成 "+finished+" / "+total+" 项     ·     提交后请标记已交     ·     日程提前 30 分钟提醒";
            var review=new DockPanel();
            var label=new DockPanel{Margin=new Thickness(0,0,0,9)};
            DockAt(label,Word("周总结",16,"#282D2A",true),Dock.Left);
            var info=Word("自动保存到本机",12,"#8A8582");info.HorizontalAlignment=HorizontalAlignment.Right;
            label.Children.Add(info);DockAt(review,label,Dock.Top);
            var reflection=new TextBox{Text=planner.Summary??"",Tag="写点本周的想法…",Style=(Style)Win.FindResource("Field"),
                AcceptsReturn=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,MaxHeight=180,VerticalAlignment=VerticalAlignment.Stretch};
            reflection.TextChanged+=(s,e)=>{planner.Summary=reflection.Text;planDirty=true;planTimer.Stop();planTimer.Start();};
            reflection.LostKeyboardFocus+=(s,e)=>SavePlanner(false);
            review.Children.Add(reflection);AddCard(grid,7,review,false,2);
        }
        void AddCard(Grid board,int at,UIElement content,bool todayCard,int span){
            var card=new Border{Child=content,Background=Brushes.White,CornerRadius=new CornerRadius(13),MinHeight=172,
                BorderThickness=new Thickness(todayCard?1.8:1),BorderBrush=Color(todayCard?"#BC6266":"#EDEBE9"),
                Padding=new Thickness(13,9,13,6),Margin=new Thickness(4)};
            Grid.SetColumn(card,at%3);Grid.SetRow(card,at/3);Grid.SetColumnSpan(card,span);board.Children.Add(card);
        }
        UIElement QuickRow(int day){
            var bar=new DockPanel{Margin=new Thickness(0,4,0,0)};
            string selected=quickChoices.ContainsKey(day)?quickChoices[day]:"个人待办";
            var choices=new ContextMenu{FontFamily=Win.FontFamily};
            var selection=Word(selected+"  ▾",12,"#5C7468");selection.MaxWidth=116;
            var choose=Link(selection,()=>choices.IsOpen=true,"选择个人待办或关联课程");
            choose.Height=26;choose.Padding=new Thickness(7,2,7,2);choose.Background=Color("#F0F5F1");
            choices.PlacementTarget=choose;choices.Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom;
            foreach(string label in new[]{"个人待办"}.Concat(Data.Lessons.Where(l=>l.Day==day).Select(l=>l.Course))){
                string picked=label;
                var menu=new MenuItem{Header=picked};
                menu.Click+=(s,e)=>{quickChoices[day]=selected=picked;selection.Text=picked+"  ▾";};
                choices.Items.Add(menu);
            }
            DockAt(bar,choose,Dock.Left);
            string draft;quickDrafts.TryGetValue(day,out draft);
            var input=new TextBox{FontSize=13,Foreground=Color("#353C36"),Background=Brushes.White,Text=draft??"",BorderThickness=new Thickness(0),Padding=new Thickness(5,3,0,2),
                ToolTip="回车添加。以 # 开头加粗，以 ! 开头标红。"};
            Action add=()=>{
                var txt=input.Text.Trim();if(txt==""){input.Focus();return;}
                if(selected=="个人待办"){
                    planner.Items.Add(new PlanItem{Id=Guid.NewGuid().ToString("N"),Day=day,Text=txt});
                    planDirty=true;if(!SavePlanner(true))return;
                }else{
                    var l=Data.Lessons.First(x=>x.Course==selected);
                    var next=new Entry{Date=Data.Iso(week.AddDays(day-1)),Course=l.Course,Period=l.Pair(),Task=txt};
                    entries=Data.Save(null,next);lastWrite=File.GetLastWriteTimeUtc(Data.ForWeek(week));UpdateMarkers();
                    if(current.Empty()&&course==l)View(next.Period,next);
                }
                quickDrafts.Remove(day);RenderBoard();
            };
            DockAt(bar,Link(Word("＋",17,"#A65E60",true),add,"添加"),Dock.Right);
            var holder=new Grid();
            var mark=Word("输入后回车添加",12,"#938F8D");mark.Margin=new Thickness(6,0,0,0);mark.IsHitTestVisible=false;
            mark.Visibility=input.Text.Length>0?Visibility.Collapsed:Visibility.Visible;
            input.TextChanged+=(s,e)=>{quickDrafts[day]=input.Text;mark.Visibility=input.Text.Length==0?Visibility.Visible:Visibility.Collapsed;};
            input.KeyDown+=(s,e)=>{if(e.Key==Key.Return){e.Handled=true;try{add();}catch(Exception ex){Warn(ex.Message);}}};
            holder.Children.Add(input);holder.Children.Add(mark);bar.Children.Add(holder);
            return new Border{BorderThickness=new Thickness(0,1,0,0),BorderBrush=Color("#EEECEA"),Child=bar};
        }
    }
}
