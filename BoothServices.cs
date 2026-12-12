using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Printing;
using System.IO;
using System.Linq;
using System.Threading;

namespace Famy {
    public sealed class InboxState {
        public string Folder="";
        public Dictionary<string,string> Seen=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        public List<string> Recent=new List<string>();
        public List<string> Pending=new List<string>();
    }

    sealed class CaptureInbox {
        const int Capacity=2048;
        readonly object gate=new object();
        InboxState state;
        readonly Dictionary<string,string> samples=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        DateTime boundary;
        bool dirty;
        public bool WriteFailed {get;private set;}
        static string Stamp(FileInfo file) {return file.Length+"/"+file.LastWriteTimeUtc.Ticks+"/"+file.CreationTimeUtc.Ticks;}
        public CaptureInbox() {
            state=Local.Read("inbox.json",new InboxState(),s=>s.Folder!=null&&s.Seen!=null&&s.Recent!=null&&s.Pending!=null&&
                s.Seen.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count()==s.Seen.Count&&
                s.Pending.All(SafeName)&&s.Seen.Keys.All(SafeName)&&s.Seen.Values.All(v=>v!=null)&&s.Recent.All(v=>v!=null));
            state.Seen=new Dictionary<string,string>(state.Seen,StringComparer.OrdinalIgnoreCase);
            Trim();
        }
        static bool SafeName(string name) {
            return !string.IsNullOrEmpty(name)&&name.IndexOfAny(Path.GetInvalidFileNameChars())<0&&
                name==Path.GetFileName(name)&&Pictures.Supported(name)&&!Local.OwnFile(name);
        }
        void Trim() {
            if(state.Recent.Count>Capacity)state.Recent.RemoveRange(0,state.Recent.Count-Capacity);
            if(state.Pending.Count>64)state.Pending.RemoveRange(0,state.Pending.Count-64);
        }
        void Begin(DateTime since) {
            if(since==boundary)return;
            boundary=since;
            // Do not hand pending or partially written files to the next visitor.
            samples.Clear();state.Pending.Clear();dirty=true;
        }
        public int Count {get {lock(gate)return state.Pending.Count;}}
        static bool Eligible(FileInfo f,DateTime since) {
            return f.Exists&&(f.Attributes&FileAttributes.ReparsePoint)==0&&f.CreationTimeUtc>since&&
                f.LastWriteTimeUtc>since&&f.LastWriteTimeUtc<=DateTime.UtcNow;
        }
        static IEnumerable<FileInfo> Files(string folder,DateTime since) {
            Local.ValidateFolder(folder);
            var files=new SortedSet<FileInfo>(Comparer<FileInfo>.Create((a,b)=>{
                int order=a.LastWriteTimeUtc.CompareTo(b.LastWriteTimeUtc);
                return order!=0?order:StringComparer.OrdinalIgnoreCase.Compare(a.Name,b.Name);
            }));
            foreach(var file in new DirectoryInfo(folder).EnumerateFiles()) {
                if(!SafeName(file.Name)||!Eligible(file,since))continue;
                files.Add(file);
                if(files.Count>Capacity)files.Remove(files.Min);
            }
            return files;
        }
        public void Scan(string folder,DateTime since=default(DateTime)) {
            if(string.IsNullOrEmpty(folder))return;
            lock(gate) {
                Begin(since);
                var files=Files(folder,since);
                if(!string.Equals(state.Folder,folder,StringComparison.OrdinalIgnoreCase)) {
                    state=new InboxState {Folder=folder};
                    samples.Clear();dirty=true;
                    if(since==DateTime.MinValue)foreach(var file in files)state.Seen[file.Name]=Stamp(file);
                }
                var found=new HashSet<string>(files.Select(file=>file.Name),StringComparer.OrdinalIgnoreCase);
                foreach(string old in state.Seen.Keys.Where(name=>!found.Contains(name)).ToArray()) {state.Seen.Remove(old);dirty=true;}
                foreach(string old in samples.Keys.Where(name=>!found.Contains(name)).ToArray())samples.Remove(old);
                if(state.Pending.RemoveAll(name=>!found.Contains(name))>0)dirty=true;
                int decoded=0;
                foreach(var file in files) {
                    string stamp=Stamp(file),old;
                    if(state.Seen.TryGetValue(file.Name,out old)&&old==stamp)continue;
                    if(state.Pending.RemoveAll(n=>string.Equals(n,file.Name,StringComparison.OrdinalIgnoreCase))>0)dirty=true;
                    if(!samples.TryGetValue(file.Name,out old)||old!=stamp){samples[file.Name]=stamp;continue;}
                    if(DateTime.UtcNow-file.LastWriteTimeUtc<TimeSpan.FromSeconds(1.3)||decoded>=4)continue;
                    Photo photo;
                    try {
                        photo=Pictures.Load(file.FullName);
                        if(Stamp(new FileInfo(file.FullName))!=stamp)continue;
                    } catch(IOException){continue;}
                    catch(UnauthorizedAccessException){continue;}
                    catch(InvalidDataException){state.Seen[file.Name]=stamp;dirty=true;continue;}
                    catch(ArgumentException){continue;}
                    catch(System.Runtime.InteropServices.ExternalException){continue;}
                    decoded++;
                    var hash=Local.Hash(photo.Bytes);
                    if(!state.Recent.Contains(hash)) {
                        state.Recent.Add(hash);
                        state.Pending.Add(file.Name);
                        Trim();
                    }
                    state.Seen[file.Name]=stamp;dirty=true;
                }
                if(dirty)Save();
            }
        }
        public Photo Take(string folder,bool latest,DateTime since=default(DateTime),bool operatorRecovery=false) {
            if(string.IsNullOrEmpty(folder))throw L.Known(new IOException(L.Get("Sélectionnez le dossier des originaux LumaBooth.")));
            lock(gate) {
                Begin(since);
                Local.ValidateFolder(folder);
                bool matches=string.Equals(state.Folder,folder,StringComparison.OrdinalIgnoreCase);
                IEnumerable<string> names=matches?state.Pending.ToArray():new string[0];
                if(latest)names=names.Reverse();
                if(operatorRecovery)names=Files(folder,DateTime.MinValue).Reverse().Select(f=>f.Name);
                foreach(string name in names) {
                    if(!SafeName(name))continue;
                    string path=Path.Combine(folder,name);
                    Photo photo;
                    string stamp;
                    try {
                        var info=new FileInfo(path);
                        if(!Eligible(info,operatorRecovery?DateTime.MinValue:since)||DateTime.UtcNow-info.LastWriteTimeUtc<TimeSpan.FromSeconds(1.3))continue;
                        stamp=Stamp(info);
                        string seen;
                        if(!operatorRecovery&&(!state.Seen.TryGetValue(name,out seen)||seen!=stamp))continue;
                        photo=Pictures.Load(path);
                        if(stamp!=Stamp(new FileInfo(path)))continue;
                    } catch(IOException){continue;}
                    catch(InvalidDataException){continue;}
                    catch(UnauthorizedAccessException){continue;}
                    catch(ArgumentException){continue;}
                    catch(System.Runtime.InteropServices.ExternalException){continue;}
                    if(matches) {
                        state.Pending.Remove(name);state.Seen[name]=stamp;
                        string hash=Local.Hash(photo.Bytes);
                        if(!state.Recent.Contains(hash))state.Recent.Add(hash);
                        Trim();dirty=true;Save();
                    }
                    return photo;
                }
                if(dirty)Save();
                return null;
            }
        }
        void Save() {
            // The session boundary is also enforced after a restart. Keep receiving in memory.
            try {
                Local.Write("inbox.json",state);
                dirty=false;WriteFailed=false;
            } catch(IOException){WriteFailed=true;}
            catch(UnauthorizedAccessException){WriteFailed=true;}
        }
    }

    static class BoothPrint {
        public static bool InteractiveQueue(string name) {
            return new[]{"PDF","XPS","OneNote","Fax","Print to File"}.Any(s=>name.IndexOf(s,StringComparison.OrdinalIgnoreCase)>=0);
        }
        public static string[] Printers() {return PrinterSettings.InstalledPrinters.Cast<string>().ToArray();}
        public static Size Paper(string format) {return format=="A4"?new Size(827,1169):new Size(394,591);}
        public static string Print(Photo photo,string printer,string format,int copies,string outputFile=null) {
            try {
                if(!Printers().Contains(printer,StringComparer.OrdinalIgnoreCase))
                    throw L.Known(new IOException(L.Get("Imprimante introuvable. Vérifiez la file sélectionnée sous Windows.")));
                return Send(photo,printer,format,copies,outputFile);
            } catch(Exception error) {
                throw L.Known(new IOException(L.Message(error,"Envoi non confirmé. Vérifiez le pilote et la file Windows avant de recommencer.")));
            }
        }
        static string Send(Photo photo,string printer,string format,int copies,string outputFile) {
            using(var image=Pictures.Crop(photo,format))
            using(var document=new PrintDocument()) {
                document.PrinterSettings.PrinterName=printer;
                if(!document.PrinterSettings.IsValid)throw L.Known(new IOException(L.Get("Imprimante introuvable. Vérifiez la file sélectionnée sous Windows.")));
                var dimensions=Paper(format);
                var sizes=document.PrinterSettings.PaperSizes.Cast<PaperSize>().ToArray();
                Func<PaperSize,int,int,bool> equivalent=(size,w,h)=>Math.Abs(Math.Min(size.Width,size.Height)-w)<=2&&
                    Math.Abs(Math.Max(size.Width,size.Height)-h)<=2;
                var exact=sizes.FirstOrDefault(size=>equivalent(size,dimensions.Width,dimensions.Height));
                var photoStock=format=="10x15"?sizes.FirstOrDefault(size=>equivalent(size,400,600)):null;
                document.DefaultPageSettings.PaperSize=exact??photoStock??new PaperSize(format,dimensions.Width,dimensions.Height);
                document.DefaultPageSettings.Landscape=image.Width>image.Height;
                document.DefaultPageSettings.Margins=new Margins(0,0,0,0);
                document.PrintController=new StandardPrintController();
                document.DocumentName="FAMY AI";
                if(outputFile!=null){
                    document.PrinterSettings.PrintToFile=true;
                    document.PrinterSettings.PrintFileName=outputFile;
                }
                int page=0;
                document.PrintPage+=(s,e)=>{
                    var bounds=e.PageSettings.PrintableArea;
                    if(e.PageSettings.Landscape&&bounds.Height>bounds.Width)
                        bounds=new RectangleF(bounds.Y,bounds.X,bounds.Height,bounds.Width);
                    float width=Math.Min(e.PageBounds.Width,bounds.Width);
                    float height=Math.Min(e.PageBounds.Height,bounds.Height);
                    if(width<=0||height<=0){width=e.PageBounds.Width;height=e.PageBounds.Height;}
                    float scale=Math.Min(width/image.Width,height/image.Height);
                    e.Graphics.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                    e.Graphics.DrawImage(image,(width-image.Width*scale)/2,(height-image.Height*scale)/2,image.Width*scale,image.Height*scale);
                    e.HasMorePages=++page<copies;
                };
                document.Print();
                if(exact!=null)return L.Get("Impression envoyée à Windows.");
                if(photoStock!=null)return L.Get("Impression envoyée sur le format photo 4 × 6 pouces du pilote.");
                return L.Get("Tirage soumis avec un format personnalisé. Vérifiez le format accepté par le pilote.");
            }
        }
    }
}
