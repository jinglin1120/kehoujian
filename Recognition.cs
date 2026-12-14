using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;
using BitmapFrame=System.Windows.Media.Imaging.BitmapFrame;

namespace ClassLog {
    internal static class Recognition {
        public static bool Accepts(string path) {
            return Regex.IsMatch(path??"", @"\.(png|jpe?g|bmp|tif{1,2}|gif|jfif)$",RegexOptions.IgnoreCase);
        }
        public static BitmapSource Load(string path) {
            if(!Accepts(path))throw new InvalidDataException("请选择 PNG、JPG、BMP、GIF 或 TIFF 格式的图片。");
            using(var input=File.OpenRead(path))return Decode(input);
        }
        public static BitmapSource Decode(Stream input) {
            if(input.Length>64L*1024*1024)throw new InvalidDataException("图片超过 64 MB，请截取要识别的部分。");
            var frame=BitmapFrame.Create(input,BitmapCreateOptions.DelayCreation|BitmapCreateOptions.IgnoreColorProfile,BitmapCacheOption.None);
            int w=frame.PixelWidth,h=frame.PixelHeight;
            if(w<1||h<1||w*(long)h>100000000L)throw new InvalidDataException("请截取文字区域后再识别。");
            int orientation=1;
            try{
                var meta=frame.Metadata as BitmapMetadata;
                if(meta!=null && meta.ContainsQuery("/app1/ifd/{ushort=274}"))
                    orientation=Convert.ToInt32(meta.GetQuery("/app1/ifd/{ushort=274}"));
            }catch(NotSupportedException){}catch(ArgumentException){}
            input.Position=0;
            var image=new BitmapImage();image.BeginInit();
            image.CacheOption=BitmapCacheOption.OnLoad;
            image.CreateOptions=BitmapCreateOptions.IgnoreColorProfile;
            image.StreamSource=input;
            double ratio=Limit(w,h);
            if(ratio<1.0)image.DecodePixelWidth=Math.Max(1,(int)(w*ratio));
            if(orientation==3)image.Rotation=Rotation.Rotate180;
            if(orientation==6)image.Rotation=Rotation.Rotate90;
            if(orientation==8)image.Rotation=Rotation.Rotate270;
            image.EndInit();image.Freeze();return image;
        }
        static double Limit(int w,int h){
            return Math.Min(1,Math.Min(5500.0/Math.Max(w,h),Math.Sqrt(9000000.0/w/h)));
        }
        // Decode and recognize in memory. A white background preserves transparent screenshot text.
        static byte[] Pixels(BitmapSource src,out int w,out int h){
            w=src.PixelWidth;h=src.PixelHeight;
            if(w<8||h<8)throw new InvalidDataException("图片太小，请选择清晰的文字截图。");
            double scale=Math.Min(Limit(w,h)*Math.Min(2.0,Math.Max(1.0,1350.0/w)),
                Math.Min(5500.0/Math.Max(w,h),Math.Sqrt(9000000.0/w/h)));
            if(Math.Abs(scale-1)>0.015)src=new TransformedBitmap(src,new ScaleTransform(scale,scale));
            if(src.Format!=PixelFormats.Pbgra32)src=new FormatConvertedBitmap(src,PixelFormats.Pbgra32,null,0);
            w=src.PixelWidth;h=src.PixelHeight;
            byte[] bytes=new byte[checked(4*w*h)];
            src.CopyPixels(bytes,w*4,0);
            for(int i=0;i<bytes.Length;i+=4){
                int add=255-bytes[i+3];
                if(add==0)continue;
                bytes[i]=(byte)Math.Min(255,bytes[i]+add);
                bytes[i+1]=(byte)Math.Min(255,bytes[i+1]+add);
                bytes[i+2]=(byte)Math.Min(255,bytes[i+2]+add);bytes[i+3]=255;
            }
            return bytes;
        }
        public static string Clean(string line) {
            // Windows inserts blanks around Chinese words and date punctuation.
            string s=Regex.Replace(line.Trim(),@"(?<=[\u3400-\u9fff，。：、；（）【】])\s+|\s+(?=[\u3400-\u9fff，。：、；（）【】])","");
            return Regex.Replace(s,@"(?<=\d)\s*([:：./-])\s*(?=\d)","$1");
        }
        public static async Task<string> ReadAsync(BitmapSource src) {
            var engine=OcrEngine.TryCreateFromLanguage(new Language("zh-Hans-CN"));
            if(engine==null)throw new InvalidOperationException("本机缺少简体中文文字识别组件。请在 Windows 语言设置中添加。");
            int w,h;var pixels=Pixels(src,out w,out h);
            using(var writer=new DataWriter()){
                writer.WriteBytes(pixels);
                using(var bitmap=SoftwareBitmap.CreateCopyFromBuffer(writer.DetachBuffer(),BitmapPixelFormat.Bgra8,w,h,BitmapAlphaMode.Premultiplied)){
                    var op=engine.RecognizeAsync(bitmap);
                    var completion=new TaskCompletionSource<OcrResult>(TaskCreationOptions.RunContinuationsAsynchronously);
                    op.Completed=(a,state)=>{
                        try{completion.TrySetResult(a.GetResults());}catch(Exception error){completion.TrySetException(error);}
                    };
                    var result=await completion.Task.ConfigureAwait(false);
                    return String.Join(Environment.NewLine,result.Lines.Select(x=>Clean(x.Text)).Where(s=>s.Length>0));
                }
            }
        }
    }
}
