using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Net;

namespace ClassLog {
    public sealed class Lesson {
        public int Day { get; set; }
        public int First { get; set; }
        public string Course { get; set; }
        public string Room { get; set; }
        public string Pair() { return First+"–"+(First+1); }
        public string Time() {
            switch(First) {
                case 1:return "08:30 – 09:50";
                case 3:return "10:20 – 11:40";
                case 5:return "11:40 – 13:05";
                case 7:return "13:05 – 14:25";
                case 9:return "14:40 – 16:00";
                default:throw new InvalidDataException("课表中的节次无法识别。");
            }
        }
    }
    public sealed class Entry {
        public string Id { get; set; }
        public string Date { get; set; }
        public string Course { get; set; }
        public string Period { get; set; }
        public string Notes { get; set; }
        public string Task { get; set; }
        public string Due { get; set; }
        public string DueOn { get; set; }
        public string RecordedOn { get; set; }
        public bool Done { get; set; }
        public string[] Checked {get;set;}
        public string[] Parts(){
            return Regex.Split(Task??"", @"[\r\n；;]+|(?<=[\u4e00-\u9fff])[，,](?=\s*[\u4e00-\u9fff])")
                .Select(s=>s.Trim()).Where(s=>s!="").ToArray();
        }
        public string[] Keys(){
            var seen=new Dictionary<string,int>();
            return Parts().Select(p=>{
                int n;seen.TryGetValue(p,out n);seen[p]=n+1;return (n+1)+"|"+p;
            }).ToArray();
        }
        public bool Complete(string key){return Done||(Checked??new string[0]).Contains(key);}
        public Entry Tick(string key,bool yes) {
            var copy=Clone();
            copy.Checked=Keys().Where(k=>k==key?yes:Complete(k)).ToArray();
            if(!yes)copy.Done=false;
            return copy;
        }
        public bool Empty() {return new[]{Notes,Task,Due,DueOn}.All(String.IsNullOrWhiteSpace);}
        public string Deadline() {
            if(String.IsNullOrEmpty(DueOn)) return Due;
            if(String.IsNullOrEmpty(Due)) return DueOn;
            if(Due.Contains(DueOn)) return Due;
            return Due+"（"+DueOn+"）";
        }
        public Entry Clone() {return (Entry)MemberwiseClone();}
        public bool EqualContent(Entry b) {
            return b!=null && Date==b.Date && Course==b.Course && Period==b.Period &&
                (Notes??"").Trim()==(b.Notes??"").Trim() && (Task??"").Trim()==(b.Task??"").Trim() &&
                (Due??"").Trim()==(b.Due??"").Trim() && (DueOn??"")== (b.DueOn??"") && Done==b.Done &&
                (Checked??new string[0]).SequenceEqual(b.Checked??new string[0]);
        }
    }
    public static class Data {
        public static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
        public static readonly string Records=Path.Combine(Root,"记录");
        public static readonly string Reports=Path.Combine(Root,"周报");
        public static readonly JavaScriptSerializer Json=new JavaScriptSerializer{ MaxJsonLength=16777216 };
        public static List<Lesson> Lessons;
        public static DateTime Today { get {return DateTime.UtcNow.AddHours(8).Date;} }
        public static string Iso(DateTime day) {return day.ToString("yyyy-MM-dd",CultureInfo.InvariantCulture);}
        public static DateTime Parse(string s) {
            DateTime d;
            if(!DateTime.TryParseExact(s,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out d))
                throw new ArgumentException("日期应写为 yyyy-MM-dd。");
            return d;
        }
        public static DateTime Monday(DateTime day) {return day.Date.AddDays(-(((int)day.DayOfWeek+6)%7));}
        public static string Weekday(DateTime day) {return "周"+"日一二三四五六"[(int)day.DayOfWeek];}
        public static string Resource(string name) {
            using(var s=Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using(var sr=new StreamReader(s,Encoding.UTF8))return sr.ReadToEnd();
        }
        public static void Init() {
            var path=Path.Combine(Root,"课表.json");
            string raw=File.Exists(path)?File.ReadAllText(path,Encoding.UTF8):Resource("schedule.json");
            Lessons=Json.Deserialize<List<Lesson>>(raw);
            if(Lessons==null || !Lessons.Any() || Lessons.Any(l=>l==null || String.IsNullOrWhiteSpace(l.Course)
                || l.Day<1 || l.Day>7 || l.First<1 || l.First>9 || l.First%2==0) ||
                Lessons.Select(l=>l.Course).Distinct().Count()!=Lessons.Count)
                throw new InvalidDataException("请检查课表中的课程、星期与节次。");
            Lessons=Lessons.OrderBy(l=>l.Day).ThenBy(l=>l.First).ToList();
            Directory.CreateDirectory(Records);
            Directory.CreateDirectory(Reports);
        }
        public static string ForWeek(DateTime d){return Path.Combine(Records,Iso(Monday(d))+".json");}
        public static List<Entry> Load(DateTime week) {
            string path=ForWeek(week);
            if(!File.Exists(path))return new List<Entry>();
            var items=Json.Deserialize<List<Entry>>(File.ReadAllText(path,Encoding.UTF8));
            if(items==null || items.Any(e=>e==null || String.IsNullOrWhiteSpace(e.Id) ||
                String.IsNullOrEmpty(e.Course) || String.IsNullOrEmpty(e.Period) || Monday(Parse(e.Date))!=Monday(week)) ||
                items.Select(e=>e.Id).Distinct().Count()!=items.Count)
                throw new InvalidDataException("周记录有误，请检查 "+path+"。原文件已保留。");
            return items;
        }
        public static void Write(string path, string data, bool backup=false) {
            string tmp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                File.WriteAllText(tmp,data,new UTF8Encoding(false));
                if(File.Exists(path)) File.Replace(tmp,path,backup?path+".bak":null);
                else File.Move(tmp,path);
            } finally {if(File.Exists(tmp)) File.Delete(tmp);}
        }
        public static List<Entry> Order(IEnumerable<Entry> list) {
            return list.OrderBy(e=>e.Date).ThenBy(e=>Lessons.FindIndex(l=>l.Course==e.Course))
                .ThenBy(e=>e.Period).ToList();
        }
        // Serialize changes across the editor and the chat importer, merging by record ID.
        public static List<Entry> Save(Entry previous,Entry next,bool skipDuplicate=false) {
            DateTime week=Monday(Parse(next.Date));
            if(next.Checked!=null)next.Checked=next.Keys().Where(k=>next.Checked.Contains(k)).ToArray();
            if(!String.IsNullOrWhiteSpace(next.DueOn))Parse(next.DueOn);
            if(String.IsNullOrEmpty(next.RecordedOn)) next.RecordedOn=Iso(Today);
            Parse(next.RecordedOn);
            if(String.IsNullOrEmpty(next.Id))next.Id=Guid.NewGuid().ToString("N");
            using(var guard=new System.Threading.Mutex(false,@"Local\ClassLog_WeekNotes_v1")) {
                bool held=false;
                try{
                    try{held=guard.WaitOne(3000);}catch(System.Threading.AbandonedMutexException){held=true;}
                    if(!held)throw new IOException("另一个窗口正在保存，请稍后重试。");
                    var list=Load(week);
                    int idx=list.FindIndex(e=>e.Id==next.Id);
                    if(idx>=0 && list[idx].EqualContent(next))return list;
                    if(previous!=null && !previous.Empty() && (idx<0 || !previous.EqualContent(list[idx])))
                        throw new IOException("这条记录已经在别处更新。请先复制未保存的文字，再重新打开程序。");
                    if(idx>=0 && previous==null)throw new IOException("记录编号已存在。");
                    if(skipDuplicate && list.Any(e=>e.EqualContent(next)))return list;
                    if(next.Empty()){if(idx<0)return list;list.RemoveAt(idx);}
                    else if(idx<0)list.Add(next.Clone());
                    else list[idx]=next.Clone();
                    list=Order(list);
                    Write(ForWeek(week),"[\r\n"+String.Join(",\r\n",list.Select(e=>"  "+Json.Serialize(e)))+"\r\n]\r\n",true);
                    return list;
                }finally{if(held)guard.ReleaseMutex();}
            }
        }
        public static void Import(string path,bool edit) {
            var e=Json.Deserialize<Entry>(File.ReadAllText(path,Encoding.UTF8));
            if(e==null||e.Empty())throw new InvalidDataException("没有可以记录的内容。");
            var lesson=Lessons.SingleOrDefault(l=>l.Course==e.Course);
            if(lesson==null)throw new InvalidDataException("不在课表中，请核对课程名。");
            if(String.IsNullOrWhiteSpace(e.Period))e.Period=lesson.Pair();
            e.Period=e.Period.Replace('-','–');
            if(!new[]{lesson.Pair(),lesson.First.ToString(),(lesson.First+1).ToString()}.Contains(e.Period))
                throw new InvalidDataException("请核对节次。");
            Entry old=null;
            if(edit) {
                old=Load(Parse(e.Date)).SingleOrDefault(x=>x.Id==e.Id);
                if(old==null)throw new InvalidDataException("未找到要更新的记录。");
                if(String.IsNullOrEmpty(e.RecordedOn))e.RecordedOn=old.RecordedOn;
            }
            Save(old,e,true);
        }
        private static string H(string v) {return WebUtility.HtmlEncode(v??"");}
        public static string Report(DateTime day) {
            DateTime week=Monday(day);
            var items=Order(Load(week).Where(i=>!i.Empty()));
            var html=new StringBuilder();
            if(items.Count==0) html.Append("<div class='empty'>这一周还没有课堂笔记、作业要求或截止时间。</div>");
            foreach(var group in items.GroupBy(e=>e.Date)) {
                DateTime date=Parse(group.Key);
                html.Append("<section><h2>"+Weekday(date)+"<span>"+date.ToString("MM.dd")+"</span></h2><div>");
                foreach(var e in group) {
                    html.Append("<article><h3>"+H(e.Course)+" <small>第 "+H(e.Period)+" 节</small></h3>");
                    if(!String.IsNullOrWhiteSpace(e.Notes))html.Append("<div class='row'><b>笔记</b><p>"+H(e.Notes)+"</p></div>");
                    if(!String.IsNullOrWhiteSpace(e.Task))html.Append("<div class='row'><b>作业</b><p>"+H(e.Task)+"</p></div>");
                    if(!String.IsNullOrWhiteSpace(e.Deadline()))html.Append("<div class='row due'><b>截止</b><p>"+H(e.Deadline())+"</p></div>");
                    if(e.Done)html.Append("<div class='done'>已提交</div>");
                    html.Append("</article>");
                }
                html.Append("</div></section>");
            }
            string file=Path.Combine(Reports,Iso(week.AddDays(4))+"-记录.html");
            string page=Resource("Report.html").Replace("{{week}}",week.ToString("yyyy.MM.dd")+" – "+week.AddDays(6).ToString("yyyy.MM.dd"))
                .Replace("{{classes}}",items.Select(e=>e.Course).Distinct().Count().ToString())
                .Replace("{{count}}",items.Count.ToString()).Replace("{{body}}",html.ToString());
            Write(file,page);
            return file;
        }
    }
}
