using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace ClassLog {
    public partial class Editor {
        public static bool DueToday(Entry e,DateTime date) {
            if(e.Done)return false;
            if(!String.IsNullOrWhiteSpace(e.DueOn))return Data.Parse(e.DueOn)==date;
            string raw=(e.Due??"").Trim();
            if(raw.Length==0)return false;
            DateTime from=Data.Parse(string.IsNullOrWhiteSpace(e.RecordedOn)?e.Date:e.RecordedOn);
            if(Regex.IsMatch(raw,"^(今天|今日|今晚|今早|今晨)"))return from==date;
            if(Regex.IsMatch(raw,"^(明天|明日|明早|明晚)"))return from.AddDays(1)==date;
            if(Regex.IsMatch(raw,"^后天"))return from.AddDays(2)==date;
            var parsed=Regex.Match(raw,@"^(?:(\d{4})[年./-])?(\d{1,2})[月./-](\d{1,2})(?!\d)");
            if(!parsed.Success)return false;
            int m=int.Parse(parsed.Groups[2].Value),d=int.Parse(parsed.Groups[3].Value);
            int y=parsed.Groups[1].Success?int.Parse(parsed.Groups[1].Value):from.Year+(from.Month==12&&m==1?1:0);
            return date.Year==y && date.Month==m && date.Day==d;
        }
        void UpdateDue() {
            var found=new List<Entry>();
            unreadable=false;
            try {
                foreach(string file in Directory.EnumerateFiles(Data.Records,"*.json")){
                    var name=Path.GetFileNameWithoutExtension(file);
                    if(!Regex.IsMatch(name,@"^\d{4}-\d\d-\d\d$")) continue;
                    try{
                        var w=Data.Parse(name);
                        if(w!=Data.Monday(w))continue;
                        foreach(var e in Data.Load(w)) if(DueToday(e,Data.Today))found.Add(e);
                    }catch{unreadable=true;}
                }
            }catch{unreadable=true;}
            pending=found.OrderBy(e=>e.Due).ThenBy(e=>e.Date).ToList();
            var b=Btn("TodayTasks");
            bool high=pending.Count>0 || unreadable;
            b.Content="今日待交  "+pending.Count+(unreadable?"  !":"");
            b.Background=high?Color("#FDE6CF"):Brushes.White;
            b.Foreground=Color(high?"#A04118":"#285848");
            b.BorderBrush=Color(high?"#F4C59C":"#DAE5DE");
            b.ToolTip=unreadable?"有部分周记录无法读取，请检查记录文件。":pending.Count>0?
                String.Join("\n",pending.Select(e=>e.Course+"   "+e.Deadline())):"今天没有已记录的到期作业";
        }
        public void RemindAtLogin() {
            EventHandler onReady=null;
            onReady=(s,e)=>{
                Win.ContentRendered-=onReady;
                if(pending.Count>0)Win.Dispatcher.BeginInvoke(new Action(ShowDue));
            };
            Win.ContentRendered+=onReady;
        }
        void ShowDue() {
            if(!Flush(true))return;
            UpdateDue();
            var dialog=new Window{Title="今日待交",Owner=Win,WindowStartupLocation=WindowStartupLocation.CenterOwner,
                Width=520,Height=410,MinHeight=270,MinWidth=415,ShowInTaskbar=false,Background=Color("#F1F5F2"),
                FontFamily=Win.FontFamily,FontSize=14,Foreground=Color("#193A33")};
            var stack=new StackPanel{Margin=new Thickness(23,18,23,20)};
            dialog.Content=new ScrollViewer{Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
            stack.Children.Add(new TextBlock{Text=Data.Today.ToString("M 月 d 日")+"   ·   今日待交 "+pending.Count+" 项",
                FontSize=20,FontWeight=FontWeights.Bold,Margin=new Thickness(0,0,0,14)});
            if(unreadable)stack.Children.Add(new TextBlock{Text="有记录无法读取，请检查“记录”文件夹。",Foreground=Color("#9D4622"),TextWrapping=TextWrapping.Wrap});
            if(pending.Count==0)stack.Children.Add(new TextBlock{
                Text="没有查到今天要交的作业。\n\n填写作业时选好到期日，跨周的作业也会在这里提醒。",
                Foreground=Color("#486459"),TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,0)});
            foreach(var e in pending){
                var entry=e;
                var card=new StackPanel{Margin=new Thickness(14,12,14,12)};
                stack.Children.Add(new Border{Background=Brushes.White,CornerRadius=new CornerRadius(10),Child=card,Margin=new Thickness(0,0,0,12)});
                card.Children.Add(new TextBlock{Text=e.Course+"　·　第 "+e.Period+" 节",FontSize=16,FontWeight=FontWeights.DemiBold,TextWrapping=TextWrapping.Wrap});
                if(!String.IsNullOrWhiteSpace(e.Task))card.Children.Add(new TextBlock{Text=e.Task,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,8,0,0)});
                card.Children.Add(new TextBlock{Text="截止　"+e.Deadline(),Foreground=Color("#A04118"),Margin=new Thickness(0,6,0,0),TextWrapping=TextWrapping.Wrap});
                var button=new Button{Content="查看记录",Style=(Style)Win.FindResource(typeof(Button)),HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,8,0,0)};
                button.Click+=(s,ev)=>{
                    var lesson=Data.Lessons.FirstOrDefault(l=>l.Course==entry.Course);
                    if(lesson==null){MessageBox.Show("课表中找不到这门课程。");return;}
                    try{GoWeek(Data.Parse(entry.Date),lesson);ShowBoard(false);View(entry.Period,entry);dialog.Close();}
                    catch(Exception ex){MessageBox.Show(ex.Message);}
                };
                card.Children.Add(button);
            }
            dialog.ShowDialog();
        }
    }
}
