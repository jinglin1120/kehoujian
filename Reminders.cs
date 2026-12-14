using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Forms=System.Windows.Forms;

namespace ClassLog {
    internal class Notice {
        public string Key,Title,Detail;
        public DateTime Start;
        public static bool InWindow(DateTime start,DateTime now){return now<start && start<=now.AddMinutes(30);}
        public static TimeSpan? TimeOf(string input){
            var m=Regex.Match((input??"").Trim(),@"^([01]?\d|2[0-3])[:：]([0-5]\d)$");
            if(!m.Success)return null;
            return new TimeSpan(Int32.Parse(m.Groups[1].Value),Int32.Parse(m.Groups[2].Value),0);
        }
        internal static IEnumerable<Notice> Collect(DateTime now,bool classes,Func<DateTime,Planner> load) {
            for(DateTime day=now.Date;day<=now.AddMinutes(30).Date;day=day.AddDays(1)){
                int index=(day-Data.Monday(day)).Days+1;
                if(classes)foreach(var l in Data.Lessons.Where(x=>x.Day==index)){
                    var start=day.Add(TimeOf(l.Time().Substring(0,5)).Value);
                    if(InWindow(start,now))yield return new Notice{Key="class-"+l.Day+"-"+l.First,Title=l.Course,Start=start,Detail="第 "+l.Pair()+" 节    "+l.Room};
                }
                var list=load(Data.Monday(day));
                foreach(var p in list.Items.Where(t=>t.Day==index && !t.Finished)){
                    var span=TimeOf(p.Time);if(!span.HasValue)continue;
                    var start=day.Add(span.Value);
                    if(InWindow(start,now))yield return new Notice{Key="event-"+p.Id,Title=p.Text,Start=start,Detail="个人日程"};
                }
            }
        }
        internal string Token(){return Start.ToString("yyyyMMddHHmm")+"-"+Key;}
    }
    public partial class Editor {
        Forms.NotifyIcon tray;
        bool quitting,classesEnabled;
        readonly DispatcherTimer noticeTimer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(10)};
        readonly HashSet<string> reminded=new HashSet<string>();
        readonly string noticeDir=Path.Combine(Data.Records,"每周待办");
        int popupNumber;
        string ledger {get{return Path.Combine(noticeDir,"已提醒.txt");}}
        string pausePath {get{return Path.Combine(noticeDir,"暂停课表提醒");}}
        void Reveal(){
            Win.Show();if(Win.WindowState==WindowState.Minimized)Win.WindowState=WindowState.Normal;
            Win.Activate();Refresh();
        }
        internal void EnableReminders(){
            Directory.CreateDirectory(noticeDir);
            classesEnabled=!File.Exists(pausePath);
            if(File.Exists(ledger))foreach(var line in File.ReadAllLines(ledger))reminded.Add(line);
            Application.Current.SessionEnding+=(s,e)=>quitting=true;
            tray=new Forms.NotifyIcon{Text="课后笺 · 日程提前 30 分钟提醒",
                Icon=System.Drawing.Icon.ExtractAssociatedIcon(System.Reflection.Assembly.GetExecutingAssembly().Location)};
            tray.DoubleClick+=(s,e)=>Reveal();
            var menu=new Forms.ContextMenuStrip();
            menu.Items.Add("打开课后笺",null,(s,e)=>Reveal());
            var toggle=new Forms.ToolStripMenuItem("上课前 30 分钟提醒"){Checked=classesEnabled};
            toggle.Click+=(s,e)=>{
                try{
                    if(classesEnabled)File.WriteAllText(pausePath,"暂停");
                    else if(File.Exists(pausePath))File.Delete(pausePath);
                    toggle.Checked=classesEnabled=!classesEnabled;CheckReminders();
                }catch(Exception ex){Warn(ex.Message);}
            };
            menu.Items.Add(toggle);
            menu.Items.Add("预览提醒弹窗",null,(s,e)=>ShowPopup(new Notice{Title="日程提醒预览",Detail="测试弹窗 · 不会新增待办",Start=DateTime.UtcNow.AddHours(8).AddMinutes(30)},30));
            menu.Items.Add(new Forms.ToolStripSeparator());
            menu.Items.Add("退出并停止提醒",null,(s,e)=>{
                quitting=true;Win.Close();
                if(tray!=null)quitting=false;else Application.Current.Shutdown();
            });
            tray.ContextMenuStrip=menu;tray.Visible=true;
            Win.Loaded+=(s,e)=>CheckReminders();
            noticeTimer.Tick+=(s,e)=>CheckReminders();noticeTimer.Start();
        }
        void StopReminders(){
            noticeTimer.Stop();planTimer.Stop();
            if(tray==null)return;
            tray.Visible=false;
            var icon=tray.Icon;tray.ContextMenuStrip.Dispose();tray.Dispose();tray=null;
            if(icon!=null)icon.Dispose();
        }
        void CheckReminders(){
            if(tray==null||quitting)return;
            try {
                var now=DateTime.UtcNow.AddHours(8);
                var pending=Notice.Collect(now,classesEnabled,w=>w==week?planner:Planner.Load(w));
                foreach(var n in pending.OrderBy(a=>a.Start)){
                    if(reminded.Contains(n.Token()))continue;
                    ShowPopup(n,(int)Math.Ceiling((n.Start-now).TotalMinutes));
                    reminded.Add(n.Token());
                    var recent=reminded.Where(x=>String.CompareOrdinal(x,now.AddDays(-3).ToString("yyyyMMdd"))>=0);
                    Data.Write(ledger,String.Join(Environment.NewLine,recent));
                }
            }catch(Exception ex){Txt("WeeklyCount").Text="日程提醒暂不可用 · "+ex.Message;}
        }
        internal Window PopupWindow(Notice n,int minutes){
            var area=SystemParameters.WorkArea;
            var popup=new Window{Title="课后笺 · 日程提醒",Width=390,Height=224,Topmost=true,
                ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.Manual,
                Left=area.Right-408,Top=Math.Max(area.Top,area.Bottom-242-((popupNumber%3)*231)),
                Background=Brushes.White,ShowActivated=false,FontFamily=Win.FontFamily};
            var panel=new StackPanel{Margin=new Thickness(20,14,20,10)};
            panel.Children.Add(Word((n.Start.Date==Data.Today?"今天 ":"明天 ")+n.Start.ToString("HH:mm")+"    ·    还有 "+minutes+" 分钟",15,"#AE484A",true));
            var title=Word(n.Title,19,"#203B32",true);title.Margin=new Thickness(0,9,0,4);title.TextWrapping=TextWrapping.Wrap;
            title.MaxHeight=54;title.ToolTip=n.Title;panel.Children.Add(title);
            panel.Children.Add(Word(n.Detail,14,"#547668"));
            var close=Link("知道了",()=>popup.Close());
            close.Style=(Style)Win.FindResource(typeof(Button));close.HorizontalAlignment=HorizontalAlignment.Right;
            close.Background=Color("#176651");close.Foreground=Brushes.White;close.Padding=new Thickness(20,7,20,7);
            close.Margin=new Thickness(0,10,0,0);close.IsCancel=true;panel.Children.Add(close);popup.Content=panel;
            return popup;
        }
        void ShowPopup(Notice n,int minutes){
            var panel=PopupWindow(n,minutes);
            popupNumber++;panel.Closed+=(s,e)=>popupNumber--;panel.Show();
        }
        void EditEvent(int day,PlanItem old) {
            DateTime date=week.AddDays(day-1);
            var dialog=new Window{Owner=Win,WindowStartupLocation=WindowStartupLocation.CenterOwner,Title="课后笺 · 日程",
                FontFamily=Win.FontFamily,FontSize=14,Background=Brushes.White,ResizeMode=ResizeMode.NoResize,
                Width=450,Height=330,ShowInTaskbar=false};
            var stack=new StackPanel{Margin=new Thickness(22,18,22,16)};
            dialog.Content=stack;
            stack.Children.Add(Word(date.ToString("M 月 d 日")+"  "+Data.Weekday(date)+"    ·    "+(old==null?"添加日程":"修改待办"),19,"#203B32",true));
            var title=new TextBox{Text=old==null?"":old.Text,Style=(Style)Win.FindResource("Field"),Tag="要做的事",Height=43,Margin=new Thickness(0,15,0,14)};
            stack.Children.Add(title);
            stack.Children.Add(Word("开始时间（24 小时制）",13,"#335649",true));
            var time=new TextBox{Text=old==null?"":old.Time??"",Style=(Style)Win.FindResource("Field"),Tag="例如 14:30，留空只记待办",Height=42,Margin=new Thickness(0,6,0,6)};
            stack.Children.Add(time);
            var tip=Word("提前 30 分钟弹窗。距离开始不足 30 分钟会立即提醒。",12,"#697C73");
            stack.Children.Add(tip);
            var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,15,0,0)};
            var cancel=Link("取消",()=>dialog.Close());cancel.IsCancel=true;
            var save=Link("保存",()=>{
                if(String.IsNullOrWhiteSpace(title.Text)){tip.Text="请填写日程内容。";title.Focus();return;}
                var at=Notice.TimeOf(time.Text);
                if(time.Text.Trim()!=""&&!at.HasValue){tip.Text="请填写有效时间，如 09:30。";time.Focus();return;}
                if(at.HasValue && date.Add(at.Value)<=DateTime.UtcNow.AddHours(8)){
                    if(MessageBox.Show(dialog,"此时间已经过去，不会弹窗。仍要保存吗？","课后笺",MessageBoxButton.YesNo,MessageBoxImage.Question)!=MessageBoxResult.Yes)return;
                }
                var item=old??new PlanItem{Id=Guid.NewGuid().ToString("N"),Day=day};
                item.Text=title.Text.Trim();item.Time=at.HasValue?date.Add(at.Value).ToString("HH:mm"):"";
                if(old==null)planner.Items.Add(item);
                ChangePlan();dialog.Close();
            });
            foreach(var b in new[]{cancel,save}){
                b.Style=(Style)Win.FindResource(typeof(Button));b.Padding=new Thickness(19,8,19,8);actions.Children.Add(b);
            }
            save.Background=Color("#176651");save.Foreground=Brushes.White;save.IsDefault=true;
            stack.Children.Add(actions);dialog.Loaded+=(s,e)=>title.Focus();dialog.ShowDialog();
        }
    }
}
