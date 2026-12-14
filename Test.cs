using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using System.Collections.Generic;
using System.Windows.Controls.Primitives;
namespace ClassLog {
    public static class Test {
        static Editor ui;
        static T F<T>(string name){return (T)ui.Win.FindName(name);}
        static void Click(string key) {F<Button>(key).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));}
        static void Snap(int w,int h,string name,Window window=null){
            var view=(FrameworkElement)(window??ui.Win).Content;
            var size=new Size(w,h);
            view.Measure(size);view.Arrange(new Rect(size));view.UpdateLayout();
            view.Dispatcher.Invoke(DispatcherPriority.Background,new Action(()=>{}));
            var bit=new RenderTargetBitmap(w,h,96,96,PixelFormats.Pbgra32);bit.Render(view);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(bit));
            using(var stream=File.Create(Path.Combine(Data.Root,name+".png")))encoder.Save(stream);
        }
        static void Check(bool value,string comment) {
            if(!value)throw new Exception(comment);
            Console.WriteLine("PASS "+comment);
        }
        static IEnumerable<T> Children<T>(DependencyObject node) where T:DependencyObject {
            for(int j=0;j<VisualTreeHelper.GetChildrenCount(node);j++){
                var child=VisualTreeHelper.GetChild(node,j);
                if(child is T)yield return (T)child;
                foreach(var more in Children<T>(child))yield return more;
            }
        }
        static void BoardTest(DateTime monday){
            Click("ThisWeek");Click("BoardTab");
            var board=F<Grid>("WeekBoard");
            Check(board.Children.Count==8,"seven daily cards plus reflection");
            Snap(1128,712,"tasks");
            var first=Data.Load(monday).First(e=>!String.IsNullOrEmpty(e.Task));
            int count=Data.Load(monday).Sum(e=>e.Keys().Count(e.Complete));
            var tick=Children<CheckBox>(board).First(c=>c.IsChecked==false);
            tick.IsChecked=true;tick.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            var db=Data.Load(monday);
            Check(db.Sum(e=>e.Keys().Count(e.Complete))==count+1,"checkbox updates and persists");
            Check(db.Any(e=>!e.Done&&e.Checked!=null&&e.Checked.Length>0),"finished and submitted independent");
            var multi=new Entry{Task="工作一\n工作二\n工作一",DueOn=Data.Iso(Data.Today)};
            var checkedOne=multi.Tick(multi.Keys()[2],true);
            Check(checkedOne.Keys().Count(checkedOne.Complete)==1&&Editor.DueToday(checkedOne,Data.Today),"multiline duplicate, reminder preserved");
            Check(new Entry{Task="任务一,任务二，任务三；第1,000页"}.Parts().Length==4,"separate short tasks without splitting numbers");
            Click("EditorTab");
            F<StackPanel>("CourseList").Children.OfType<Button>().First().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Click("CheckView");
            Check(F<ScrollViewer>("PartView").Visibility==Visibility.Visible,"per-course checklist");
            Snap(1128,712,"check");
            Click("BoardTab");Snap(1128,712,"checked");
            var personal=Children<TextBox>(board).Last();personal.Text="周总结测试";
            Click("NextWeek");Click("BackWeek");
            Check(Planner.Load(monday).Summary=="周总结测试","weekly reflection saved independently");
            var fakeDate=new DateTime(2026,12,14,8,0,0);
            var plan=new Planner();
            var n=Notice.Collect(fakeDate,true,w=>plan).Single();
            Check(n.Start==fakeDate.AddMinutes(30)&&n.Title=="大学语文与写作","one popup per two-period class");
            Check(!Notice.Collect(fakeDate.AddSeconds(-1),true,w=>plan).Any(),"no early popup");
            Check(!Notice.InWindow(n.Start,n.Start)&&Notice.InWindow(n.Start,n.Start.AddMinutes(-10)),"no late popup and catch-up");
            plan.Items.Add(new PlanItem{Day=1,Id="n",Text="跨周检查",Time="00:15"});
            var prior=fakeDate.Date.AddMinutes(-15);
            var upcoming=Notice.Collect(prior,false,w=>w==fakeDate.Date?plan:new Planner()).Single();
            Check(upcoming.Title=="跨周检查"&&upcoming.Start==prior.AddMinutes(30),"midnight cross-week event");
            plan.Items[0].Finished=true;
            Check(!Notice.Collect(prior,false,w=>plan).Any(),"completed event skipped");
            var pop=ui.PopupWindow(n,30);
            Check(pop.Topmost&&pop.ShowActivated==false,"topmost reminder without stealing focus");
            Snap(372,182,"popup",pop);pop.Close();
        }
        static void ScanTest(DateTime monday) {
            var article=new TextBlock{FontFamily=new FontFamily("Microsoft YaHei UI"),FontSize=34,Foreground=Brushes.Black,
                Text="大学语文与写作\n课堂笔记：议论文的结构\n作业要求：完成一篇短文\n截止时间：今天下午五点前提交",LineHeight=58};
            var mock=new Border{Background=Brushes.White,Padding=new Thickness(32),Child=article};
            mock.Measure(new Size(840,310));mock.Arrange(new Rect(0,0,840,310));mock.UpdateLayout();
            var bitmap=new RenderTargetBitmap(840,310,96,96,PixelFormats.Pbgra32);
            bitmap.Render(mock);bitmap.Freeze();
            var png=new PngBitmapEncoder();png.Frames.Add(BitmapFrame.Create(bitmap));
            string path=Path.Combine(Data.Root,"ocr-sample.png");
            using(var file=File.Create(path))png.Save(file);
            var source=Recognition.Load(path);
            var raw=System.Threading.Tasks.Task.Run(()=>Recognition.ReadAsync(source)).GetAwaiter().GetResult();
            Console.WriteLine(raw);
            Check(raw.Contains("今天")&&raw.Contains("作业"),"Chinese OCR from PNG");
            var scan=new ScanDialog(ui.Win,monday,Data.Lessons[1],"3");
            Snap(1016,662,"scanempty",scan.Win);
            int before=Data.Load(monday).Count;
            scan.Populate(source,raw);
            Snap(1016,662,"scanreview",scan.Win);
            Check(((ComboBox)scan.Win.FindName("Courses")).SelectedItem==Data.Lessons[0],"correct course from OCR");
            Check(Suggestions.Parse("大学语文写作\n作业一",Data.Today).Course==Data.Lessons[0],"single damaged character in title");
            Check(Suggestions.Parse("作业：今天下午五点前完成短文",Data.Today).Deadline=="今天下午五点前","preserve time of day");
            Check(before==Data.Load(monday).Count,"no write before confirmation");
            var target=Suggestions.Parse("大学语文与写作\n课堂笔记：段落写作\n作业要求：提交短文\n截止时间：今天17:00",Data.Today);
            Check(target.Course==Data.Lessons[0]&&target.Notes.Contains("段落写作")&&target.Assignment.Contains("提交短文")&&target.On==Data.Today,"course, notes, homework, date");
            Check(Suggestions.DateFrom("下次课前",Data.Today)==null&&Suggestions.DateFrom("明天或后天",Data.Today)==null,"ambiguous dates");
            Check(Suggestions.DateFrom("12月18日18:00前",new DateTime(2026,12,14))==new DateTime(2026,12,18),"explicit date");
            scan.Populate(source,"大学语文与写作\n作业：测试图文录入\n截止时间：今天 17:00");
            ((ComboBox)scan.Win.FindName("Periods")).SelectedIndex=2;
            ((TextBox)scan.Win.FindName("Assignment")).Text="校对过的测试内容";
            scan.SaveRecord();ui.ApplyScan(scan.Saved);
            Check(scan.Saved.Course==Data.Lessons[0].Course&&scan.Saved.Period=="2"&&scan.Saved.Task=="校对过的测试内容"&&Editor.DueToday(scan.Saved,Data.Today),"confirm edited OCR, second period, due today");
            scan.SaveRecord();
            Check(Data.Load(monday).Count==before+1,"no duplicate or overwritten entries");
            Check(File.ReadAllText(Data.Report(monday)).Contains("校对过的测试内容"),"OCR in weekly report");
            scan.Populate(source,"");
            Check(!((Button)scan.Win.FindName("Save")).IsEnabled,"empty result not saved");
            scan.Win.Close();
        }
        [STAThread]public static int Main(){
            try{
                if(Directory.Exists(Data.Records)&&Directory.EnumerateFiles(Data.Records).Any())
                    throw new Exception("Use a fresh test directory with no notes.");
                var app=new Application();Data.Init();
                var monday=Data.Monday(Data.Today);
                Check(Data.Monday(new DateTime(2027,1,3))==new DateTime(2026,12,28),"year transition");
                Check(Data.Lessons.Count==12 && Data.Lessons.Last().Day==5,"12 courses");
                ui=new Editor();Snap(1074,692,"blank");Click("EditorTab");
                var row=F<StackPanel>("CourseList").Children.OfType<Button>().First();
                row.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                F<TextBox>("Notes").Text="测试笔记 <script>1</script> & ABC\n第二行";
                F<TextBox>("Task").Text="测试作业 A";
                F<TextBox>("Due").Text="今天 16:00";
                F<DatePicker>("DueOn").SelectedDate=Data.Today;
                Click("First");
                Check(Data.Load(monday).Count==1,"autosave on switching");
                F<TextBox>("Notes").Text="第一节的记录";
                Click("Second");
                F<TextBox>("Task").Text="第二节的记录";
                Click("Pair");
                Check(F<TextBox>("Task").Text=="测试作业 A","separate versus paired");
                Click("NewEntry");F<TextBox>("Task").Text="测试作业 B";F<TextBox>("Due").Text="明天";
                Click("PrevEntry");Check(F<TextBox>("Task").Text=="测试作业 A","two assignments");
                Snap(1074,692,"filled");
                Snap(870,560,"small");
                Check(F<Button>("TodayTasks").Content.ToString().Contains("1"),"due today");
                F<CheckBox>("Done").IsChecked=true;Click("NextClass");
                Check(F<Button>("TodayTasks").Content.ToString().Contains("0"),"completed");
                Click("BackWeek");
                Check(String.IsNullOrEmpty(F<TextBox>("Task").Text),"week isolation");
                F<TextBox>("Task").Text="跨周测试";F<DatePicker>("DueOn").SelectedDate=Data.Today;
                Click("ThisWeek");
                Check(F<Button>("TodayTasks").Content.ToString().Contains("1"),"cross-week due");
                var records=Data.Load(monday);
                Check(records.Count==4 && records.All(k=>k.Course=="大学语文与写作"),"persistent records");
                Check(File.Exists(Data.ForWeek(monday)+".bak"),"backup");
                var html=File.ReadAllText(Data.Report(monday));
                Check(!html.Contains("<script>")&&html.Contains("&lt;script&gt;")&&html.Contains("第二行"),"escaped multiline notes");
                Check(!html.Contains("跨周测试")&&!html.Contains("摄影基础")&&html.Contains("测试作业 B"),"weekly filtering");
                Check(File.ReadAllText(Data.Report(monday.AddDays(7))).Contains("还没有"),"empty week");
                var next=new Entry{Date=Data.Iso(monday),Course=Data.Lessons[0].Course,Period="1",Task="测试录入",Due="今天中午"};
                string input=Path.Combine(Data.Root,"chat.json");Data.Write(input,Data.Json.Serialize(next));
                Data.Import(input,false);Data.Import(input,false);
                Check(Data.Load(monday).Count==5,"duplicate chat import");
                ui.Refresh();
                var incoming=Data.Load(monday).First(e=>e.Task=="测试录入");
                Check(Editor.DueToday(incoming,Data.Today),"relative date");
                incoming.Done=true;
                Data.Write(input,Data.Json.Serialize(incoming));Data.Import(input,true);
                Check(Data.Load(monday).First(e=>e.Task=="测试录入").Done,"mark handed in");
                Check(Editor.DueToday(new Entry{RecordedOn="2026-12-30",Due="1月1日 14:30"},new DateTime(2027,1,1)),"next year deadline");
                Check(!Editor.DueToday(new Entry{RecordedOn="2026-12-30",Due="下次上课"},new DateTime(2027,1,1)),"don't guess");
                ScanTest(monday);
                BoardTest(monday);
                ui.Win.Close();app.Shutdown();return 0;
            }catch(Exception ex){Console.WriteLine(ex.ToString());return 1;}
        }
    }
}
