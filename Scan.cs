using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace ClassLog {
    public partial class Editor {
        void ShowScan(Func<BitmapSource> start) {
            if(!Flush(true))return;
            var dialog=new ScanDialog(Win,week,course,slot);
            dialog.Win.Owner=Win;
            if(start!=null)dialog.Win.Loaded+=(s,e)=>dialog.Begin(start);
            if(dialog.Win.ShowDialog()!=true)return;
            ApplyScan(dialog.Saved);
        }
        internal void ApplyScan(Entry saved) {
            var lesson=Data.Lessons.First(l=>l.Course==saved.Course);
            GoWeek(Data.Parse(saved.Date),lesson);
            View(saved.Period,saved);
            if(boardOpen)RenderBoard();
            if(DueToday(saved,Data.Today))SetStatus("今天要交 · "+saved.Deadline(),true);
            else SetStatus("图片文字已保存到本机");
        }
    }
    internal class ScanDialog {
        internal readonly Window Win;
        internal Entry Saved;
        readonly DateTime week;
        readonly Lesson initial;
        readonly string originalSlot;
        bool busy,closed,zoomed,setting,edited;
        T Find<T>(string key) where T:FrameworkElement {return (T)Win.FindName(key);}
        Button B(string key){return Find<Button>(key);}
        TextBox Text(string key){return Find<TextBox>(key);}
        TextBlock Label(string key){return Find<TextBlock>(key);}
        ComboBox Courses {get{return Find<ComboBox>("Courses");}}
        ComboBox Periods {get{return Find<ComboBox>("Periods");}}
        DatePicker On {get{return Find<DatePicker>("On");}}
        Lesson Choice {get{return (Lesson)Courses.SelectedItem;}}
        Image Img {get{return Find<Image>("Picture");}}
        ScrollViewer Panel {get{return Find<ScrollViewer>("PicturePanel");}}
        static Brush Ink(string c){return (Brush)new BrushConverter().ConvertFromString(c);}
        public ScanDialog(Window owner,DateTime monday,Lesson lesson,string slot){
            week=monday;initial=lesson;originalSlot=slot;
            Win=(Window)XamlReader.Parse(Data.Resource("Scan.xaml"));
            Win.Resources.MergedDictionaries.Add(owner.Resources);
            Win.Width=Math.Min(Win.Width,SystemParameters.WorkArea.Width-12);
            Win.Height=Math.Min(Win.Height,SystemParameters.WorkArea.Height-12);
            Win.Closed+=(s,e)=>closed=true;
            B("Pick").Click+=(s,e)=>{
                var picker=new OpenFileDialog{Title="选择课堂笔记或作业截图",Filter="图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.jfif",Multiselect=false};
                if(picker.ShowDialog(Win)==true)Begin(()=>Recognition.Load(picker.FileName));
            };
            B("Paste").Click+=(s,e)=>Begin(ReadClipboard);
            B("Original").Click+=(s,e)=>ShowImage(true);
            B("Transcript").Click+=(s,e)=>ShowImage(false);
            B("Zoom").Click+=(s,e)=>Zoom(!zoomed);
            B("ToNotes").Click+=(s,e)=>Move("Assignment","Notes");
            B("ToTask").Click+=(s,e)=>Move("Notes","Assignment");
            B("Save").Click+=(s,e)=>{
                try{SaveRecord();Win.DialogResult=true;}
                catch(Exception ex){Status("保存失败。"+ex.Message,true);}
            };
            Courses.SelectionChanged+=(s,e)=>SetCourse();
            Courses.ItemsSource=Data.Lessons;
            Courses.SelectedItem=lesson;
            foreach(var name in new[]{"Notes","Assignment","Deadline"})
                Text(name).TextChanged+=(s,e)=>{if(!setting)edited=true;Update();};
            Text("Deadline").TextChanged+=(s,e)=>{
                if(!setting)On.SelectedDate=Suggestions.DateFrom(Text("Deadline").Text,Data.Today);
                Update();
            };
            On.SelectedDateChanged+=(s,e)=>{if(!setting)edited=true;Update();};
            On.DateValidationError+=(s,e)=>{e.ThrowException=false;Status("请用日历选择有效的到期日。",true);};
            HookInput(Win,Begin);Update();
        }
        static BitmapSource ReadClipboard(){
            if(Clipboard.ContainsFileDropList()){
                var files=Clipboard.GetFileDropList();
                if(files.Count!=1)throw new InvalidDataException("请一次复制一张图片。");
                return Recognition.Load(files[0]);
            }
            if(Clipboard.ContainsData("PNG")){
                var raw=Clipboard.GetData("PNG");
                var stream=raw as Stream;
                if(stream!=null){if(stream.CanSeek)stream.Position=0;return Recognition.Decode(stream);}
                if(raw is byte[])using(var ms=new MemoryStream((byte[])raw))return Recognition.Decode(ms);
            }
            var image=Clipboard.GetImage();
            if(image==null)throw new InvalidDataException("剪贴板中没有图片，请先截图或复制一张图片。");
            // DIB clipboard bitmaps can have a zeroed alpha channel.
            if(image.Format==PixelFormats.Bgra32) image=new FormatConvertedBitmap(image,PixelFormats.Bgr32,null,0);
            return image;
        }
        internal static void HookInput(Window w,Action<Func<BitmapSource>> receive){
            w.AllowDrop=true;
            w.PreviewKeyDown+=(s,e)=>{
                if(e.Key!=Key.V || Keyboard.Modifiers!=ModifierKeys.Control || e.IsRepeat)return;
                try{
                    if(!Clipboard.ContainsImage() && !Clipboard.ContainsData("PNG") && !Clipboard.ContainsFileDropList())return;
                    e.Handled=true;receive(ReadClipboard);
                }catch(Exception ex){MessageBox.Show(w,"无法粘贴图片。"+ex.Message,"课后笺");}
            };
            DragEventHandler over=(s,e)=>{
                if(!e.Data.GetDataPresent(DataFormats.FileDrop))return;
                e.Effects=DragDropEffects.Copy;e.Handled=true;
            };
            w.PreviewDragEnter+=over;w.PreviewDragOver+=over;
            w.PreviewDrop+=(s,e)=>{
                if(!e.Data.GetDataPresent(DataFormats.FileDrop))return;
                e.Handled=true;
                var files=e.Data.GetData(DataFormats.FileDrop) as string[];
                if(files==null || files.Length!=1){MessageBox.Show(w,"请一次拖入一张图片。","课后笺");return;}
                w.Dispatcher.BeginInvoke(new Action(()=>{
                    try{receive(()=>Recognition.Load(files[0]));}
                    catch(Exception ex){MessageBox.Show(w,ex.Message,"课后笺");}
                }));
            };
        }
        void SetCourse(){
            if(Choice==null)return;
            var day=week.AddDays(Choice.Day-1);
            Label("LessonDate").Text=day.ToString("yyyy.MM.dd")+"   "+Data.Weekday(day);
            var periods=new[]{Choice.Pair(),Choice.First.ToString(),(Choice.First+1).ToString()};
            Periods.ItemsSource=periods.Select(p=>"第 "+p+" 节").ToArray();
            Periods.SelectedIndex=Choice==initial?Math.Max(0,Array.IndexOf(periods,originalSlot)):0;
        }
        void Move(string from,string to){
            if(String.IsNullOrWhiteSpace(Text(from).Text))return;
            Text(to).Text=(Text(to).Text.TrimEnd()+Environment.NewLine+Text(from).Text).Trim();
            Text(from).Clear();Text(to).Focus();
        }
        void ShowImage(bool image){
            bool loaded=Img.Source!=null;
            Find<Border>("DropArea").Visibility=loaded?Visibility.Collapsed:Visibility.Visible;
            Panel.Visibility=loaded&&image?Visibility.Visible:Visibility.Collapsed;
            Text("Raw").Visibility=image?Visibility.Collapsed:Visibility.Visible;
            B("Original").Background=image?Ink("#DFEEE6"):Brushes.Transparent;
            B("Transcript").Background=!image?Ink("#DFEEE6"):Brushes.Transparent;
            B("Zoom").IsEnabled=image&&loaded;
        }
        void Zoom(bool big){
            zoomed=big;
            Panel.VerticalScrollBarVisibility=Panel.HorizontalScrollBarVisibility=big?ScrollBarVisibility.Auto:ScrollBarVisibility.Disabled;
            Img.Stretch=big?Stretch.Fill:Stretch.Uniform;
            Img.Width=big?Math.Min(5000,Math.Max(Panel.ActualWidth*1.8,((BitmapSource)Img.Source).PixelWidth)):double.NaN;
            Img.Height=big?Img.Width*((BitmapSource)Img.Source).PixelHeight/((BitmapSource)Img.Source).PixelWidth:double.NaN;
            Panel.ScrollToHome();B("Zoom").Content=big?"适应窗口":"放大";
        }
        void Status(string value,bool alert=false){
            Label("Status").Text=value;Label("Status").Foreground=Ink(alert?"#A44822":"#31644F");
        }
        void Update(){
            bool can=!busy;
            bool notes=!String.IsNullOrWhiteSpace(Text("Notes").Text);
            bool work=!String.IsNullOrWhiteSpace(Text("Assignment").Text);
            B("Save").IsEnabled=can&&(notes||work||!String.IsNullOrWhiteSpace(Text("Deadline").Text));
            B("Pick").IsEnabled=B("Paste").IsEnabled=can;
            B("ToNotes").IsEnabled=can&&work;B("ToTask").IsEnabled=can&&notes;
            B("Transcript").IsEnabled=Text("Raw").Text.Length>0;
            foreach(var name in new[]{"Notes","Assignment","Deadline"})Text(name).IsReadOnly=busy;
            On.IsEnabled=Courses.IsEnabled=Periods.IsEnabled=can;
            bool sameDay=On.SelectedDate==Data.Today;
            var hint=Label("DueHint");
            hint.Text=sameDay?"今天要交，保存后会出现在「今日待交」。":
                (On.SelectedDate.HasValue?"已匹配到期日，请对照原图确认日期和时间。":"“今天、明天”按导入当天计算。可用日历修改日期。");
            hint.Foreground=Ink(sameDay?"#A44822":"#62786F");
        }
        internal async void Begin(Func<BitmapSource> getImage){
            if(busy||closed)return;
            if(edited && B("Save").IsEnabled && MessageBox.Show(Win,"换图会替换还未保存的校对内容。继续吗？","图片识别",
                MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            busy=true;Update();Status("正在本机识别图片…");
            try{
                var src=getImage();
                if(!src.IsFrozen){src=src.Clone();src.Freeze();}
                string result=await Task.Run(()=>Recognition.ReadAsync(src));
                if(!closed)Populate(src,result);
            }catch(Exception ex){
                if(!closed)Status("未能读取图片。"+ex.Message,true);
            }finally{
                busy=false;
                if(!closed)Update();
            }
        }
        internal void Populate(BitmapSource src,string raw){
            var suggest=Suggestions.Parse(raw,Data.Today);
            setting=true;
            try {
                Img.Source=src;Zoom(false);ShowImage(true);
                Text("Raw").Text=raw;
                Courses.SelectedItem=suggest.Course??initial;SetCourse();
                Label("Suggestion").Text=suggest.Course==null?"未匹配到唯一课名，已选当前课程，请核对。":
                    suggest.ApproximateTitle!=null?"课名为近似匹配，请确认课程和节次。":"已从图片匹配课名，请核对上课日期和节次。";
                Label("Suggestion").Foreground=Ink(suggest.Course==null||suggest.ApproximateTitle!=null?"#A44822":"#62786F");
                Text("Notes").Text=suggest.Notes;Text("Assignment").Text=suggest.Assignment;
                Text("Deadline").Text=suggest.Deadline;On.SelectedDate=suggest.On;
                if(String.IsNullOrWhiteSpace(raw))Status("没有识别出文字。请尝试截取清晰的文字区域，或手动补录。",true);
                else Status("识别完成。请对照原图检查，尤其是数字、截止时间和提交方式。");
            }finally{setting=false;edited=false;Update();}
        }
        internal void SaveRecord(){
            if(!B("Save").IsEnabled||Choice==null||Periods.SelectedIndex<0)throw new InvalidOperationException("请先确认课程和内容。");
            string period=Periods.SelectedIndex==0?Choice.Pair():(Choice.First+Periods.SelectedIndex-1).ToString();
            var entry=new Entry{Course=Choice.Course,Date=Data.Iso(week.AddDays(Choice.Day-1)),Period=period,
                Notes=Text("Notes").Text.Trim(),Task=Text("Assignment").Text.Trim(),Due=Text("Deadline").Text.Trim(),
                DueOn=On.SelectedDate.HasValue?Data.Iso(On.SelectedDate.Value):"",RecordedOn=Data.Iso(Data.Today)};
            var records=Data.Save(null,entry,true);
            Saved=records.First(e=>e.EqualContent(entry));
        }
    }
}
