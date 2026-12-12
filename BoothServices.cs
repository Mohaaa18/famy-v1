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
        readonly object gate=new object();
        InboxState state;
        readonly Dictionary<string,string> samples=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        static string Stamp(FileInfo file) {return file.Length+"/"+file.LastWriteTimeUtc.Ticks;}
        public CaptureInbox() {state=Local.Read("inbox.json",new InboxState());}
        public int Count {get {lock(gate)return state.Pending.Count;}}
        public void Scan(string folder) {
            if(string.IsNullOrEmpty(folder))return;
            lock(gate) {
                var files=Directory.EnumerateFiles(folder).Where(file=>Pictures.Supported(file)&&!Local.OwnFile(file))
                    .Select(file=>new FileInfo(file)).Where(file=>file.Exists)
                    .OrderBy(file=>file.LastWriteTimeUtc).ThenBy(file=>file.Name,StringComparer.OrdinalIgnoreCase).ToArray();
                if(!string.Equals(state.Folder,folder,StringComparison.OrdinalIgnoreCase)) {
                    // Begin observing at the time the operator selects a different event directory.
                    state=new InboxState {Folder=folder};
                    foreach(var file in files)state.Seen[file.Name]=Stamp(file);
                    samples.Clear();
                    Save();
                    return;
                }
                bool changed=false;
                var found=new HashSet<string>(files.Select(file=>file.Name),StringComparer.OrdinalIgnoreCase);
                foreach(string old in state.Seen.Keys.Where(name=>!found.Contains(name)).ToArray()) {state.Seen.Remove(old);changed=true;}
                foreach(string old in samples.Keys.Where(name=>!found.Contains(name)).ToArray())samples.Remove(old);
                if(state.Pending.RemoveAll(name=>!found.Contains(name))>0)changed=true;
                foreach(var file in files) {
                    string stamp=Stamp(file),old;
                    if(state.Seen.TryGetValue(file.Name,out old)&&old==stamp)continue;
                    if(!samples.TryGetValue(file.Name,out old)||old!=stamp){samples[file.Name]=stamp;continue;}
                    if(DateTime.UtcNow-file.LastWriteTimeUtc<TimeSpan.FromSeconds(1.3))continue;
                    try {
                        var photo=Pictures.Load(file.FullName);
                        var after=new FileInfo(file.FullName);
                        if(Stamp(after)!=stamp)continue;
                        var hash=Local.Hash(photo.Bytes);
                        if(!state.Recent.Contains(hash)) {
                            state.Recent.Add(hash);
                            state.Pending.RemoveAll(name=>string.Equals(name,file.Name,StringComparison.OrdinalIgnoreCase));
                            state.Pending.Add(file.Name);
                            if(state.Recent.Count>750)state.Recent.RemoveAt(0);
                        }
                        state.Seen[file.Name]=stamp;changed=true;
                    } catch(IOException) {
                        // The file may still be open for writing. The next scan can pick it up.
                    } catch(InvalidDataException) {}
                    catch(ArgumentException) {}
                    catch(System.Runtime.InteropServices.ExternalException) {}
                }
                if(changed)Save();
            }
        }
        public Photo Take(string folder,bool latest) {
            if(string.IsNullOrEmpty(folder))throw L.Known(new IOException(L.Get("Sélectionnez le dossier des originaux LumaBooth.")));
            lock(gate) {
                bool matches=string.Equals(state.Folder,folder,StringComparison.OrdinalIgnoreCase);
                var names=matches?state.Pending.ToArray():new string[0];
                if(latest)names=names.Reverse().Concat(Directory.EnumerateFiles(folder)
                    .Where(file=>Pictures.Supported(file)&&!Local.OwnFile(file))
                    .OrderByDescending(File.GetLastWriteTimeUtc).Select(Path.GetFileName)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                foreach(string name in names) {
                    if(name!=Path.GetFileName(name))continue;
                    string path=Path.Combine(folder,name);
                    try {
                        var info=new FileInfo(path);
                        if(!info.Exists||DateTime.UtcNow-info.LastWriteTimeUtc<TimeSpan.FromSeconds(1.3))continue;
                        string before=Stamp(info);
                        var photo=Pictures.Load(path);
                        if(before!=Stamp(new FileInfo(path)))continue;
                        if(matches) {
                            state.Pending.Remove(name);state.Seen[name]=before;
                            string hash=Local.Hash(photo.Bytes);
                            if(!state.Recent.Contains(hash))state.Recent.Add(hash);
                            if(state.Recent.Count>750)state.Recent.RemoveAt(0);
                            Save();
                        }
                        return photo;
                    } catch(IOException) {}
                    catch(InvalidDataException) {}
                    catch(ArgumentException) {}
                }
                return null;
            }
        }
        void Save() {Local.Write("inbox.json",state);}
    }

    static class BoothPrint {
        public static string[] Printers() {return PrinterSettings.InstalledPrinters.Cast<string>().ToArray();}
        public static Size Paper(string format) {return format=="A4"?new Size(827,1169):new Size(394,591);}
        public static string Print(Photo photo,string printer,string format,int copies,string outputFile=null) {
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
