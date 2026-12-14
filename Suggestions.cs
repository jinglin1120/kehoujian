using System;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace ClassLog {
    internal sealed class Suggestions {
        public Lesson Course;
        public string ApproximateTitle;
        public string Notes="", Assignment="", Deadline="";
        public DateTime? On;
        const string dateWord=@"(?:今天|今日|今晚|今早|明天|明日|明晚|明早|后天|(?:本|这|下)(?:周|星期)[一二三四五六日天]|(?<!\d)(?:\d{4}[年./-])?\d{1,2}[月./-]\d{1,2}(?!\d)[日号]?)";
        const string dueLabel=@"(?:截止(?:时间|日期|到|至)?|截至(?:时间|日期)?|提交(?:时间|日期|期限)|上交(?:时间|日期)|交作业时间|最晚(?:提交时间|于)?|请于)";
        const string taskWord=@"作业|提交|上交|交到|交给|交齐|交一|上传|发到|发给|完成|交纸质|交电子|打卡|交稿|截止|截至|收齐|布置|请交|交$|交[。！]";
        public static string Normalize(string value){
            return Regex.Replace(Recognition.Clean((value??"").Normalize(NormalizationForm.FormKC)),@"(?<=\d) +(?=\d)","");
        }
        public static DateTime? DateFrom(string input,DateTime today) {
            var s=Normalize(input);
            var matches=Regex.Matches(s,dateWord);
            if(matches.Count!=1)return null;
            string part=matches[0].Value;
            if(part.StartsWith("今"))return today.Date;
            if(part.StartsWith("明"))return today.Date.AddDays(1);
            if(part=="后天")return today.Date.AddDays(2);
            if(part.Contains("周")||part.Contains("星期")){
                int dow="一二三四五六日".IndexOf(part.Last());
                if(dow<0)dow=6;
                return Data.Monday(today).AddDays(dow+(part.StartsWith("下")?7:0));
            }
            var nums=Regex.Matches(part,@"\d+").Cast<Match>().Select(m=>Int32.Parse(m.Value)).ToArray();
            int month=nums[nums.Length-2],day=nums.Last();
            int year=nums.Length==3?nums[0]:today.Year+(today.Month==12 && month==1?1:0);
            if(year<=0||year>9999||month<1||month>12||day<1||day>DateTime.DaysInMonth(year,month))return null;
            return new DateTime(year,month,day);
        }
        static string Key(string s){
            return Regex.Replace(Normalize(s),@"[\s()（）]","").ToUpperInvariant();
        }
        static string Heading(string line) {
            string plain=Regex.Replace(Key(line),@"^(课程名称|课程|科目)[:：]?","");
            return Regex.Replace(plain,@"[^\u4e00-\u9fff]","").Replace("丿","");
        }
        // Allow one dropped, added or misread character in an isolated course heading.
        static bool CloseTitle(string a,string b) {
            if(b.Length<6 || Math.Abs(a.Length-b.Length)>1)return false;
            int first=0;
            while(first<Math.Min(a.Length,b.Length)&&a[first]==b[first])first++;
            if(first==Math.Min(a.Length,b.Length))return true;
            return a.Substring(first+(a.Length>=b.Length?1:0))==b.Substring(first+(b.Length>=a.Length?1:0));
        }
        static string FindDeadline(string line) {
            var label=Regex.Match(line,dueLabel+@"\s*[:：]?\s*(?<rest>.+)");
            if(label.Success && !Regex.IsMatch(label.Groups["rest"].Value,@"^[，,。！!：:；; ]+$")){
                string rest=label.Groups["rest"].Value;
                if(!Regex.IsMatch(line.Substring(0,label.Index),dateWord)||Regex.IsMatch(rest,dateWord))
                    return rest.Trim().TrimEnd('。','，',',','；',';');
            }
            var date=Regex.Match(line,dateWord+@"|下次课前|下节课前|周[一二三四五六日天]|星期[一二三四五六日天]");
            if(!date.Success)return "";
            var clause=Regex.Split(line.Substring(date.Index),@"[，,。；;！!\r\n]")[0];
            var time=Regex.Match(clause,@"^(.{0,15}?(?:[0-2]?\d[:：][0-5]\d|[零一二两三四五六七八九十\d]{1,3}[点时](?:半|[0-5]?\d分?)?|课前|放学前)(?:之前|以前|前)?)");
            if(time.Success)return time.Value;
            return date.Value;
        }
        public static Suggestions Parse(string raw,DateTime today) {
            var r=new Suggestions();
            string text=Key(raw);
            var possible=Data.Lessons.Where(l=>text.Contains(Key(l.Course))).ToArray();
            if(possible.Length==1)r.Course=possible[0];
            var notes=new StringBuilder();var homework=new StringBuilder();
            bool work=false;
            var lines=raw.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)
                .Select(v=>v.Trim()).Where(v=>v!="").ToList();
            if(possible.Length==0) {
                var hits=lines.Where(s=>s.Length<32).SelectMany(s=>Data.Lessons
                    .Where(l=>CloseTitle(Heading(s),Heading(l.Course))).Select(l=>new{lesson=l,title=s})).ToList();
                if(hits.Select(h=>h.lesson).Distinct().Count()==1){
                    r.Course=hits[0].lesson;r.ApproximateTitle=hits[0].title;
                }
            }
            for(int i=0;i<lines.Count;i++){
                string orig=lines[i],line=Normalize(orig);
                if(r.Course!=null && lines.Count>1 && (orig==r.ApproximateTitle||Key(Regex.Replace(line,@"^(课程名称|课程|科目)[:：]?",""))==Key(r.Course.Course)))continue;
                if(Regex.IsMatch(line,@"^(课堂笔记|今日笔记|笔记|课堂内容|知识点)"))work=false;
                else if(Regex.IsMatch(line,taskWord)||Regex.IsMatch(line,dueLabel))work=true;
                if(work && r.Deadline.Length==0){
                    string clue=FindDeadline(line);
                    if(clue!="" && Regex.Matches(line,dateWord).Count<=1 && (Regex.IsMatch(line,taskWord+"|"+dueLabel)||Regex.IsMatch(line,@"^"+dateWord))){
                        r.Deadline=clue;
                        r.On=DateFrom(clue,today);
                    }
                }
                if(work && r.Deadline.Length>0 && Regex.IsMatch(line,"^"+dueLabel) &&
                   line.TrimEnd('。','，',',','；',';').EndsWith(r.Deadline) && homework.Length>0)continue;
                if(work)homework.AppendLine(orig);else notes.AppendLine(orig);
            }
            r.Notes=notes.ToString().Trim();r.Assignment=homework.ToString().Trim();
            return r;
        }
    }
}
