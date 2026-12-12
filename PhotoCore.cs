using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Famy {
    public class Style {
        public string id { get; set; }
        public string name { get; set; }
        public string nameEn { get; set; }
        public string category { get; set; }
        public string summary { get; set; }
        public string summaryEn { get; set; }
        public string image { get; set; }
        public string prompt { get; set; }
        public string DisplayName {get {return L.Language=="en"&&!string.IsNullOrEmpty(nameEn)?nameEn:name;}}
        public string DisplaySummary {get {return L.Language=="en"&&!string.IsNullOrEmpty(summaryEn)?summaryEn:summary;}}
        public override string ToString() { return DisplayName; }
    }

    public class Settings {
        public int Version=2, IdleSeconds=120;
        public bool Simulation = true, Kiosk, RequireZdr=true;
        public string Input = "", Output = "", Printer = "", Format = "10x15", Model = "", AdultProvider = "", PinSalt = "", PinHash = "";
        public int Retention;
        public Dictionary<string, string> Prompts = new Dictionary<string, string>(), Variants = new Dictionary<string, string>();
    }

    public class Model {
        public string Id, Name;
        public bool Text, ImagesApi;
        public override string ToString() { return Name; }
    }

    public class Entry {
        public string Date, Style, StyleId, Model, State, GenerationId;
        internal bool Submitted;
        internal Entry Snapshot() {return (Entry)MemberwiseClone();}
        public double Seconds;
        public decimal? Cost;
        public string Details {
            get { return Seconds.ToString("0.0",L.Culture) + " s  ·  " + (Cost.HasValue ? Cost.Value.ToString("0.######",L.Culture) + " USD" : L.Get("Coût indisponible")); }
        }
    }

    public class Photo {
        public string Name;
        public byte[] Bytes;
        public byte[] SourceBytes;
        public bool SourcePng;
    }

    sealed class Generation {
        public Photo Photo;
        public Entry Entry;
        public string Error;
        public readonly List<string> Warnings=new List<string>();
    }

    static class Local {
        public const string KeyEnvironmentVariable = "OPENROUTER_API_KEY";
        public static string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FAMY AI", "Data");
        public static string Photos { get { return Path.Combine(Root, "Photos"); } }
        public static readonly string Assets = AppDomain.CurrentDomain.BaseDirectory;
        public static JavaScriptSerializer Json { get { return new JavaScriptSerializer { MaxJsonLength = 95000000 }; } }

        static readonly HashSet<string> unreadable=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly object writes=new object();
        internal static bool IsTest;
        internal static string TestEnvironmentKey="";
        public static string Warning="";
        public static string ReadText(string path,int limit=4000000) {
            using(var stream=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                if(stream.Length>limit)throw new InvalidDataException();
                using(var reader=new StreamReader(stream,new UTF8Encoding(false,true)))return reader.ReadToEnd();
            }
        }
        // Never substitute unlocked defaults for an unreadable security configuration.
        public static Settings LoadSettings() {
            string path=Path.Combine(Root,"settings.json");
            try {
                string text;
                try {text=ReadText(path);}
                catch(FileNotFoundException) {
                    if(File.Exists(path)||Directory.EnumerateFileSystemEntries(Root,"settings.required").Any())throw new InvalidDataException();
                    return new Settings();
                }
                var keys=new HashSet<string>(StringComparer.Ordinal);
                using(var reader=System.Runtime.Serialization.Json.JsonReaderWriterFactory.CreateJsonReader(
                    Encoding.UTF8.GetBytes(text),new System.Xml.XmlDictionaryReaderQuotas {MaxDepth=8,MaxStringContentLength=4000000})) {
                    while(reader.Read())
                        if(reader.Depth==1&&reader.NodeType==System.Xml.XmlNodeType.Element&&!keys.Add(reader.LocalName))
                            throw new InvalidDataException();
                }
                var raw=Json.DeserializeObject(text) as Dictionary<string,object>;
                if(raw==null||!text.TrimStart().StartsWith("{")||!(raw["Kiosk"] is bool)||!(raw["Simulation"] is bool)||
                    !(raw["PinSalt"] is string)||!(raw["PinHash"] is string)||!(raw["Retention"] is int))
                    throw new InvalidDataException();
                bool legacy=!raw.ContainsKey("Version");
                if(legacy) {
                    if(!(raw["MinorProvider"] is string)||raw.ContainsKey("RequireZdr")||raw.ContainsKey("IdleSeconds"))throw new InvalidDataException();
                } else if(!object.Equals(raw["Version"],2)||!(raw["RequireZdr"] is bool)||!(raw["IdleSeconds"] is int))
                    throw new InvalidDataException();
                var allowed=new HashSet<string>(typeof(Settings).GetFields().Select(f=>f.Name));
                if(raw.Keys.Any(k=>!allowed.Contains(k)&&!(legacy&&k=="MinorProvider")))throw new InvalidDataException();
                var s=Json.ConvertToType<Settings>(raw);
                if(s.PinHash.Length==0 ? s.Kiosk||s.PinSalt.Length!=0 :
                    Convert.FromBase64String(s.PinHash).Length!=32||Convert.FromBase64String(s.PinSalt).Length!=24)
                    throw new InvalidDataException();
                if(s.Retention<0||s.Retention>365||s.IdleSeconds<30||s.IdleSeconds>3600)
                    throw new InvalidDataException();
                s.Input=s.Input??"";s.Output=s.Output??"";s.Model=s.Model??"";s.Printer=s.Printer??"";
                if(s.Format!="A4")s.Format="10x15";
                s.Prompts=s.Prompts??new Dictionary<string,string>();
                s.Variants=s.Variants??new Dictionary<string,string>();
                if(legacy) {
                    string other=raw["MinorProvider"] as string;
                    // Never promote a minors-only route. Preserve the stricter policy on a shared tag.
                    s.RequireZdr=!string.IsNullOrEmpty(other)||string.IsNullOrEmpty(s.AdultProvider);
                    if(!string.IsNullOrEmpty(other)&&other!=s.AdultProvider)s.AdultProvider="";
                }
                if(!raw.ContainsKey("AdultProvider")||!(raw["AdultProvider"] is string)||!ValidProvider(s.AdultProvider))s.AdultProvider="";
                foreach(string folder in new[]{s.Input,s.Output})
                    if(folder.Length>0&&(!Path.IsPathRooted(folder)||Path.GetFullPath(folder).Length==0))throw new InvalidDataException();
                if(!s.Simulation&&s.AdultProvider=="")Warning=L.Get("Configurez le fournisseur dans les réglages opérateur.");
                return s;
            } catch(Exception) {
                throw L.Known(new IOException(L.Get("Réglages de sécurité illisibles. Accès bloqué. Restaurez settings.json depuis une sauvegarde fiable ou consultez la procédure de récupération.")));
            }
        }
        public static bool ValidProvider(string value) {
            return !string.IsNullOrEmpty(value)&&!value.StartsWith("sk-",StringComparison.OrdinalIgnoreCase)&&value.Length<=160&&Regex.IsMatch(value,@"\A[a-zA-Z0-9][a-zA-Z0-9._-]*(/[a-zA-Z0-9][a-zA-Z0-9._-]*)*\z");
        }
        public static T Read<T>(string file,T fallback,Func<T,bool> valid) where T:class {
            string path=Path.Combine(Root,file);
            try {
                string data=ReadText(path);
                var value=Json.Deserialize<T>(data.Trim());
                if(value==null||!valid(value))throw new InvalidDataException();
                return value;
            } catch(FileNotFoundException) {return fallback;}
            catch(Exception error) {
                bool preserved=false;
                if(error is InvalidDataException||!(error is IOException||error is UnauthorizedAccessException)) {
                    try {File.Move(path,path+"."+Guid.NewGuid().ToString("N")+".invalid");preserved=true;}
                    catch(IOException) {}
                    catch(UnauthorizedAccessException) {}
                }
                if(!preserved)lock(writes)unreadable.Add(path);
                Warning+=L.Format("Lecture impossible de {0}. Les valeurs par défaut sont utilisées pour cette ouverture.",file)+" ";
                return fallback;
            }
        }
        public static void Write(string file, object data) {
            var serialized=Json.Serialize(data);
            if(file=="settings.json"&&Regex.IsMatch(serialized,@"sk-or-v[0-9]+-[A-Za-z0-9_-]{12,}",RegexOptions.IgnoreCase))
                throw L.Known(new IOException(L.Get("Une clé semble figurer dans un réglage. Utilisez uniquement le champ Nouvelle clé API.")));
            var bytes=Encoding.UTF8.GetBytes(serialized);
            if(bytes.Length>4000000||bytes.Length==0)throw new IOException();
            lock(writes) {
                if(unreadable.Contains(Path.Combine(Root,file)))throw new IOException();
                if(file=="settings.json"&&!File.Exists(Path.Combine(Root,"settings.required")))
                    CreateBytes(Path.Combine(Root,"settings.required"),new byte[]{1});
                WriteBytes(Path.Combine(Root,file),bytes);
            }
        }
        public static void WriteBytes(string file, byte[] bytes) {Commit(file,bytes,true);}
        public static void CreateBytes(string file, byte[] bytes) {Commit(file,bytes,false);}
        static void Commit(string file,byte[] bytes,bool replace) {
            string tmp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
            lock(writes) {
                bool created=false;
                try {
                    using(var stream=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                        created=true;
                        stream.Write(bytes,0,bytes.Length);
                        stream.Flush(true);
                    }
                    if(replace&&File.Exists(file))File.Replace(tmp,file,null);
                    else File.Move(tmp,file);
                } finally {
                    if(created&&File.Exists(tmp))File.Delete(tmp);
                }
            }
        }
        static string EnvironmentKey { get { return IsTest?TestEnvironmentKey:(Environment.GetEnvironmentVariable(KeyEnvironmentVariable) ?? "").Trim(); } }
        public static bool HasEnvironmentKey { get { return EnvironmentKey.Length > 0; } }
        public static bool HasSavedKey { get { return File.Exists(Path.Combine(Root, "router.dpapi")); } }
        public static bool HasKey { get { return HasEnvironmentKey || HasSavedKey; } }
        public static string Key {
            get {
                string fromEnvironment = EnvironmentKey;
                if (fromEnvironment.Length > 0) return fromEnvironment;
                string path = Path.Combine(Root, "router.dpapi");
                if (File.Exists(path)&&new FileInfo(path).Length>16384)throw L.Known(new IOException(L.Get("Clé enregistrée illisible")));
                if (!File.Exists(path)) throw L.Known(new InvalidOperationException(L.Get("Enregistrez une clé OpenRouter dans les paramètres.")));
                try {
                    var clear = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
                    try { return Encoding.UTF8.GetString(clear); }
                    finally { Array.Clear(clear,0,clear.Length); }
                } catch (CryptographicException error) {
                    throw L.Known(new IOException(L.Format("DPAPI 0x{0} · Clé illisible. Reprenez le compte Windows d’origine ou remplacez explicitement la clé.",error.HResult.ToString("X8"))));
                }
            }
        }
        public static void StoreKey(string secret, bool forget) {
            string path = Path.Combine(Root, "router.dpapi");
            secret = (secret ?? "").Trim();
            if (secret.Length > 0) {
                if (secret.Length > 500 || secret.Any(c=>c<=32||c>=127)) throw L.Known(new IOException(L.Get("Collez une seule clé API, sans espaces internes.")));
                var clear=Encoding.UTF8.GetBytes(secret);
                try { WriteBytes(path, ProtectedData.Protect(clear, null, DataProtectionScope.CurrentUser)); }
                catch(CryptographicException) {throw L.Known(new IOException(L.Get("Windows DPAPI ne peut pas protéger la clé pour ce compte. Ouvrez FAMY AI dans votre session Windows habituelle. La clé enregistrée n’a pas été modifiée.")));}
                finally { Array.Clear(clear,0,clear.Length); }
            }
            else if (forget) File.Delete(path);
        }
        public static string Hash(byte[] bytes) {
            using (var algorithm = SHA256.Create()) return Convert.ToBase64String(algorithm.ComputeHash(bytes));
        }
        public static string HashPin(string pin, string salt) {
            using (var hash = new Rfc2898DeriveBytes(pin, Convert.FromBase64String(salt), 120000)) {
                byte[] derived=hash.GetBytes(32);
                try{return Convert.ToBase64String(derived);}
                finally{Array.Clear(derived,0,derived.Length);}
            }
        }
        public static string Salt() {
            var bytes = new byte[24];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            return Convert.ToBase64String(bytes);
        }
        public static bool OwnFile(string path) {
            return Regex.IsMatch(Path.GetFileName(path), @"^FAMY-(copy-)?[a-f0-9]{32}\.(jpg|png)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        }
        public static bool Inside(string folder, string file) {
            string prefix = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string target = Path.GetFullPath(file).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }
        public static void CheckFolder(string folder) {
            try {
                for(var current=new DirectoryInfo(folder);current!=null;current=current.Parent)
                    if((File.GetAttributes(current.FullName)&FileAttributes.ReparsePoint)!=0)
                        throw L.Known(new IOException(L.Get("Utilisez un dossier direct, sans lien ni jonction.")));
            } catch(FileNotFoundException){throw new DirectoryNotFoundException();}
        }
        public static void ValidateFolder(string folder) {
            CheckFolder(folder);
            if(Inside(Root,folder)||Inside(Path.Combine(Path.GetDirectoryName(Root),"Application"),folder))throw L.Known(new IOException(L.Get("Choisissez un dossier hors du stockage interne FAMY.")));
        }
        public static void CheckExport(string input,string destination) {
            if(!string.IsNullOrEmpty(input)&&Inside(input,destination))
                throw L.Known(new IOException(L.Get("Enregistrez hors du dossier des originaux LumaBooth.")));
            ValidateFolder(Path.GetDirectoryName(destination));
        }
        public static void Keep(Photo photo) {
            CheckFolder(Root);
            Directory.CreateDirectory(Photos);
            CheckFolder(Photos);
            CreateBytes(Path.Combine(Photos,"FAMY-copy-"+Guid.NewGuid().ToString("N")+".jpg"),photo.Bytes);
        }
        public static void Purge(int days, bool all) {
            if(!all&&days==0)return;
            if(days<0||days>365)throw new ArgumentOutOfRangeException();
            DateTime cutoff=DateTime.UtcNow.AddDays(-days);
            bool failed=false;
            try {
                CheckFolder(Photos);
                foreach(string file in Directory.EnumerateFiles(Photos)) {
                    // Older FAMY-<guid> names were also used by exports. Do not guess ownership.
                    if(!Regex.IsMatch(Path.GetFileName(file),@"\AFAMY-copy-[a-f0-9]{32}\.jpg\z"))continue;
                    try {
                        CheckFolder(Photos);
                        if((File.GetAttributes(file)&FileAttributes.ReparsePoint)!=0){failed=true;continue;}
                        if(all||File.GetLastWriteTimeUtc(file)<cutoff)File.Delete(file);
                    } catch(IOException){failed=true;}
                    catch(UnauthorizedAccessException){failed=true;}
                }
            } catch(DirectoryNotFoundException){return;}
            catch(IOException){failed=true;}
            catch(UnauthorizedAccessException){failed=true;}
            if(failed)throw L.Known(new IOException(L.Get("Certaines copies locales n’ont pas pu être purgées.")));
        }
        public static List<Style> Catalogue() {
            try {
                var styles=Json.Deserialize<List<Style>>(ReadText(Path.Combine(Assets,"modes.json")));
                if(styles==null||styles.Count!=24||styles.Any(s=>s==null||
                    new[]{s.id,s.name,s.nameEn,s.summary,s.summaryEn,s.prompt}.Any(string.IsNullOrWhiteSpace)||
                    !Regex.IsMatch(s.id,@"\A[a-z0-9-]+\z")||s.image!="illustrations/"+s.id+".jpg"||
                    !new[]{"Enfants","Famille","Soirée","Styles"}.Contains(s.category))||
                    styles.Select(s=>s.id).Distinct().Count()!=styles.Count||styles.Select(s=>s.prompt).Distinct().Count()!=styles.Count)
                    throw new InvalidDataException();
                return styles;
            } catch(Exception){throw L.Known(new IOException(L.Get("Catalogue invalide.")));}
        }
    }

    static class Pictures {
        public static bool Supported(string file) {
            return new[] {".jpg", ".jpeg", ".png"}.Contains(Path.GetExtension(file).ToLowerInvariant());
        }
        // Reject oversized rasters before asking GDI+ to materialize their pixels.
        static void CheckRaster(byte[] bytes) {
            if(bytes==null||bytes.Length<12||bytes.Length>60000000)throw L.Known(new InvalidDataException(L.Get("Photo incomplète.")));
            int width=0,height=0,end=bytes.Length;
            Func<int,int> word=i=>bytes[i]*256+bytes[i+1];
            if(word(0)==0xffd8) {
                if(word(end-2)!=0xffd9)throw L.Known(new InvalidDataException(L.Get("Fichier JPEG incomplet.")));
                int pos=2;
                while(pos+9<=end&&bytes[pos++]==255) {
                    int marker=bytes[pos++];
                    if(marker==255){pos--;continue;}
                    int length=word(pos);
                    if(length<2||pos+length>end||marker==0xda)break;
                    if(marker==0xc0||marker==0xc1||marker==0xc2) {
                        if(length<8)break;
                        height=word(pos+3);width=word(pos+5);break;
                    }
                    pos+=length;
                }
            } else if(word(0)==0x8950) {
                if(end<45||Encoding.ASCII.GetString(bytes,end-8,4)!="IEND"||Encoding.ASCII.GetString(bytes,12,4)!="IHDR")
                    throw L.Known(new InvalidDataException(L.Get("Fichier PNG incomplet.")));
                width=(word(16)<<16)|word(18);height=(word(20)<<16)|word(22);
            } else throw L.Known(new InvalidDataException(L.Get("Le fichier doit contenir une image JPEG ou PNG.")));
            if(width<=0||height<=0)throw L.Known(new InvalidDataException(L.Get("La photo est corrompue ou illisible.")));
            if(Math.Max(width,height)>65535)throw L.Known(new InvalidDataException(L.Get("Limite de 65 535 pixels par côté dépassée.")));
            if((long)width*height>60000000)throw L.Known(new InvalidDataException(L.Get("La photo dépasse 60 mégapixels.")));
        }
        public static Bitmap BitmapOf(byte[] bytes, int maxEdge = 4096) {
            CheckRaster(bytes);
            using (var memory = new MemoryStream(bytes, false))
            using (var image = Image.FromStream(memory, true, true)) {
                if ((long)image.Width * image.Height > 60000000) throw L.Known(new InvalidDataException(L.Get("La photo dépasse 60 mégapixels.")));
                if (image.PropertyIdList.Contains(0x112)) {
                    var rotations = new[] {0, 0, 4, 2, 6, 5, 1, 7, 3};
                    var tag=image.GetPropertyItem(0x112).Value;
                    int orientation=tag.Length>0?tag[0]:0;
                    if (orientation < rotations.Length) image.RotateFlip((RotateFlipType)rotations[orientation]);
                }
                double scale = Math.Min(1, maxEdge / (double)Math.Max(image.Width, image.Height));
                return Render(image, Math.Max(1, (int)Math.Round(image.Width * scale)), Math.Max(1, (int)Math.Round(image.Height * scale)), false, false);
            }
        }
        public static Bitmap Render(Image image, int width, int height, bool crop, bool simulate) {
            var bitmap = new Bitmap(width, height, PixelFormat.Format24bppRgb);
            try {
                using (var graphics = Graphics.FromImage(bitmap))
                using (var attributes = new ImageAttributes()) {
                    graphics.Clear(Color.White);
                    graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    double factor = crop ? Math.Max(width / (double)image.Width, height / (double)image.Height) : Math.Min(width / (double)image.Width, height / (double)image.Height);
                    int w = (int)Math.Round(image.Width * factor), h = (int)Math.Round(image.Height * factor);
                    if (simulate) attributes.SetColorMatrix(new ColorMatrix(new[] {
                        new[]{.34f,.27f,.24f,0f,0f},new[]{.66f,.55f,.49f,0f,0f},new[]{.13f,.10f,.09f,0f,0f},
                        new[]{0f,0f,0f,1f,0f},new[]{.025f,.013f,.004f,0f,1f}
                    }));
                    attributes.SetWrapMode(WrapMode.TileFlipXY);
                    graphics.DrawImage(image, new Rectangle((width-w)/2, (height-h)/2, w, h), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attributes);
                }
                return bitmap;
            } catch {bitmap.Dispose();throw;}
        }
        public static byte[] Encode(Image image, bool png = false) {
            using (var memory = new MemoryStream()) {
                if (png) image.Save(memory, ImageFormat.Png);
                else {
                    using (var parameters = new EncoderParameters(1)) {
                        parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 95L);
                        image.Save(memory, ImageCodecInfo.GetImageEncoders().First(x => x.MimeType == "image/jpeg"), parameters);
                    }
                }
                return memory.ToArray();
            }
        }
        public static Photo Load(string path) {
            var info = new FileInfo(path);
            if (info.Length > 60000000) throw L.Known(new InvalidDataException(L.Get("Choisissez une photo de moins de 60 Mo.")));
            using (var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                if (source.Length > 60000000) throw L.Known(new InvalidDataException(L.Get("Choisissez une photo de moins de 60 Mo.")));
                var bytes = new byte[(int)source.Length];
                int offset = 0;
                while (offset < bytes.Length) {
                    int read = source.Read(bytes, offset, bytes.Length - offset);
                    if (read == 0) throw new EndOfStreamException();
                    offset += read;
                }
                try {
                    using (var bitmap = BitmapOf(bytes))
                        return new Photo {Name=info.Name, Bytes=Encode(bitmap),SourceBytes=bytes,SourcePng=bytes[0]==137};
                } catch(ArgumentException) {throw L.Known(new InvalidDataException(L.Get("La photo est corrompue ou illisible.")));}
            }
        }
        public static void Export(Photo photo, string destination, bool png,bool share=true) {
            byte[] data;
            if(!share&&photo.SourceBytes!=null&&photo.SourcePng==png)data=photo.SourceBytes;
            else if(photo.SourceBytes==null&&!png)data=photo.Bytes;
            else using(var bitmap=BitmapOf(photo.SourceBytes??photo.Bytes,int.MaxValue))
                data=Encode(bitmap,png);
            CreatePhotoFile(destination,data);
        }
        static void CreatePhotoFile(string destination,byte[] data) {
            try { Local.CreateBytes(destination,data); }
            catch(IOException) {
                if(File.Exists(destination))throw L.Known(new IOException(L.Get("Ce fichier existe déjà. Choisissez un autre nom.")));
                throw;
            }
        }
        public static Bitmap Crop(Photo photo, string format) {
            using (var bitmap = BitmapOf(photo.SourceBytes??photo.Bytes)) {
                int w = format == "A4" ? 2480 : 1181, h = format == "A4" ? 3508 : 1772;
                return bitmap.Width > bitmap.Height ? Render(bitmap,h,w,true,false) : Render(bitmap,w,h,true,false);
            }
        }
    }

    sealed class RouterError : IOException {
        public readonly int Status;
        public RouterError(string message,int status=0) : base(message) { Status=status;L.Known(this); }
    }

    static class Router {
        internal static HttpClient Client = new HttpClient(new HttpClientHandler {
            AllowAutoRedirect=false, UseCookies=false, AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate
        }) {
            BaseAddress=new Uri("https://openrouter.ai/api/v1/"), MaxResponseContentBufferSize=95000000,
            Timeout=TimeSpan.FromSeconds(155)
        };
        public static void Initialize() { ServicePointManager.SecurityProtocol=SecurityProtocolType.SystemDefault; }

        static RouterError TransportError(HttpRequestException error,bool keyCheck) {
            WebException web=null;
            SocketException socket=null;
            System.Security.Authentication.AuthenticationException tls=null;
            System.ComponentModel.Win32Exception native=null;
            for(Exception item=error;item!=null;item=item.InnerException) {
                if(web==null)web=item as WebException;
                if(socket==null)socket=item as SocketException;
                if(tls==null)tls=item as System.Security.Authentication.AuthenticationException;
                if(native==null)native=item as System.ComponentModel.Win32Exception;
            }
            if(web!=null) {
                var response=web.Response as HttpWebResponse;
                if(response!=null) {
                    using(response)return HttpError((int)response.StatusCode,null,keyCheck,false);
                }
            }
            string cause=L.Get("La connexion à OpenRouter a échoué avant une réponse HTTP.");
            if(web!=null&&web.Status==WebExceptionStatus.TrustFailure)
                cause=L.Get("Le certificat HTTPS n’a pas passé la validation Windows.");
            else if(tls!=null||(web!=null&&web.Status==WebExceptionStatus.SecureChannelFailure))
                cause=L.Get("La négociation TLS avec OpenRouter a échoué.");
            else if(web!=null&&web.Status==WebExceptionStatus.ProxyNameResolutionFailure)
                cause=L.Get("Windows ne peut pas résoudre le nom du proxy.");
            else if((web!=null&&web.Status==WebExceptionStatus.NameResolutionFailure)||
                    (socket!=null&&(socket.SocketErrorCode==SocketError.HostNotFound||socket.SocketErrorCode==SocketError.TryAgain)))
                cause=L.Get("Windows ne peut pas résoudre le nom openrouter.ai.");
            else if(socket!=null&&socket.SocketErrorCode==SocketError.AccessDenied)
                cause=L.Get("Windows ou une règle de sécurité a refusé la connexion réseau.");
            else if(socket!=null&&socket.SocketErrorCode==SocketError.ConnectionRefused)
                cause=L.Get("Le serveur ou un intermédiaire a refusé la connexion TCP.");
            else if((web!=null&&web.Status==WebExceptionStatus.Timeout)||(socket!=null&&socket.SocketErrorCode==SocketError.TimedOut))
                cause=L.Get("Le réseau n’a pas répondu dans le délai imparti.");
            var codes=new List<string>();
            if(web!=null)codes.Add(web.Status.ToString());
            if(socket!=null)codes.Add("Winsock "+socket.NativeErrorCode+" / "+socket.SocketErrorCode);
            else if(native!=null)codes.Add("Windows 0x"+native.NativeErrorCode.ToString("X8"));
            if(tls!=null)codes.Add("TLS 0x"+tls.HResult.ToString("X8"));
            if(codes.Count==0)codes.Add("HRESULT 0x"+error.HResult.ToString("X8"));
            return new RouterError(cause+" ["+string.Join(" · ",codes)+"]");
        }

        static RouterError HttpError(int status,int? apiCode,bool keyCheck,bool nonJson) {
            string cause;
            switch(apiCode??status) {
                case 400: cause=keyCheck?L.Get("Le serveur a rejeté la requête de vérification."):L.Get("Demande incompatible avec ce modèle.");break;
                case 401: cause=L.Get("Clé invalide ou révoquée.");break;
                case 402: cause=L.Get("Crédits OpenRouter insuffisants.");break;
                case 403: cause=L.Get("Accès refusé par le serveur ou une règle d’accès.");break;
                case 404: cause=keyCheck?L.Get("Endpoint de vérification introuvable."):L.Get("Modèle ou endpoint indisponible.");break;
                case 407: cause=L.Get("Le proxy Windows exige une authentification.");break;
                case 429: cause=L.Get("Trop de demandes. Patientez avant de réessayer.");break;
                case 503: cause=keyCheck?L.Get("Service de vérification temporairement indisponible."):L.Get("Service indisponible ou aucun fournisseur autorisé.");break;
                default: cause=status>=300&&status<400?L.Get("Redirection HTTPS refusée."):status>=500?L.Get("Service distant temporairement indisponible."):L.Get("Le serveur a refusé la demande.");break;
            }
            string code="HTTP "+status+(apiCode.HasValue&&apiCode.Value!=status?" · "+L.Get("code API")+" "+apiCode.Value:"");
            return new RouterError(code+" · "+cause+(nonJson?" "+L.Get("La réponse ne contient pas de JSON lisible."):""),status);
        }

        static async Task<Dictionary<string,object>> Send(string route, string key, object body = null, int timeout = 20, CancellationToken token = default(CancellationToken), Entry attempt=null) {
            using (var cancel = CancellationTokenSource.CreateLinkedTokenSource(token))
            using (var request = new HttpRequestMessage(body == null ? HttpMethod.Get : HttpMethod.Post, route)) {
                cancel.CancelAfter(TimeSpan.FromSeconds(timeout));
                bool keyCheck=route=="key";
                if(key!=null) {
                    if(key.Length==0||key.Any(character=>character<=32||character>=127))throw new FormatException(L.Get("Format de clé API invalide."));
                    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
                }
                request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                if (body != null) request.Content = new StringContent(Local.Json.Serialize(body), Encoding.UTF8, "application/json");
                HttpResponseMessage response;
                token.ThrowIfCancellationRequested();
                if(attempt!=null)attempt.Submitted=true;
                try { response = await Client.SendAsync(request, cancel.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) {
                    token.ThrowIfCancellationRequested();
                    throw new RouterError(L.Format("Délai dépassé (TIMEOUT, {0} s) avant une réponse HTTP.",timeout)+
                        (keyCheck?"":" "+L.Get("Vérifiez votre activité avant de relancer une demande payante.")));
                }
                catch (HttpRequestException error) { throw TransportError(error,keyCheck); }
                using (response) {
                    Dictionary<string,object> payload = null;
                    try { payload = Local.Json.Deserialize<Dictionary<string,object>>(await response.Content.ReadAsStringAsync().ConfigureAwait(false)); }
                    catch (ArgumentException) {}
                    catch (InvalidOperationException) {}
                    if(attempt!=null) {
                        var id=At(payload,"id") as string;
                        if(string.IsNullOrEmpty(id)&&response.Headers.Contains("X-Generation-Id"))
                            id=response.Headers.GetValues("X-Generation-Id").FirstOrDefault();
                        if(id!=null&&Regex.IsMatch(id,@"\A[a-zA-Z0-9._-]{1,160}\z")&&id!=key&&!id.StartsWith("sk-",StringComparison.OrdinalIgnoreCase))
                            attempt.GenerationId=id;
                    }
                    object error = At(payload,"error");
                    if (!response.IsSuccessStatusCode || error != null) {
                        int code;
                        int? apiCode=int.TryParse(Convert.ToString(At(error,"code")),out code)?(int?)code:null;
                        throw HttpError((int)response.StatusCode,apiCode,keyCheck,payload==null);
                    }
                    if(keyCheck&&response.StatusCode!=HttpStatusCode.OK)
                        throw new RouterError("HTTP "+(int)response.StatusCode+" · "+L.Get("Statut inattendu pour GET /api/v1/key."),(int)response.StatusCode);
                    if (payload == null) throw new RouterError("HTTP "+(int)response.StatusCode+" · "+L.Get("Réponse OpenRouter illisible."),(int)response.StatusCode);
                    return payload;
                }
            }
        }
        static object At(object item, string key) {
            var dictionary = item as Dictionary<string,object>;
            object value;
            return dictionary != null && dictionary.TryGetValue(key,out value) ? value : null;
        }
        static IEnumerable<object> Items(object item) {
            var sequence = item as System.Collections.IEnumerable;
            return sequence == null || item is string ? Enumerable.Empty<object>() : sequence.Cast<object>();
        }
        static decimal? Amount(object item) {
            decimal value;
            var culture=System.Globalization.CultureInfo.InvariantCulture;
            return decimal.TryParse(Convert.ToString(item,culture),System.Globalization.NumberStyles.Float,culture,out value)?value:(decimal?)null;
        }
        public static async Task<string> CheckKey(string key) {
            var data = await Send("key",key);
            if(!(At(data,"data") is Dictionary<string,object>))
                throw new RouterError(L.Get("HTTPS établi, mais la réponse ne contient pas les données attendues de GET /api/v1/key."));
            var remaining = Amount(At(At(data,"data"),"limit_remaining"));
            return remaining.HasValue ? L.Format("Connexion valide · limite restante de la clé : {0}",remaining.Value) + " USD" : L.Get("Connexion OpenRouter valide.");
        }
        static async Task<List<Model>> ChatModels(string key,CancellationToken cancel) {
            var data = await Send("models?input_modalities=image&output_modalities=image&endpoints=%2Fapi%2Fv1%2Fchat%2Fcompletions",key,null,20,cancel);
            return Items(At(data,"data")).Where(item =>
                (At(item,"endpoints")==null||Items(At(item,"endpoints")).Contains("/api/v1/chat/completions"))&&
                Items(At(At(item,"architecture"),"input_modalities")).Contains("image") &&
                Items(At(At(item,"architecture"),"output_modalities")).Contains("image"))
                .Select(item => new Model {Id=Convert.ToString(At(item,"id")), Name=Convert.ToString(At(item,"name")),
                    Text=Items(At(At(item,"architecture"),"output_modalities")).Contains("text")})
                .ToList();
        }
        static async Task<List<Model>> ImageModels(string key,CancellationToken cancel) {
            var data = await Send("images/models",key,null,20,cancel);
            return Items(At(data,"data")).Where(OneReference)
                .Select(item=>new Model {Id=Convert.ToString(At(item,"id")),Name=Convert.ToString(At(item,"name")),ImagesApi=true}).ToList();
        }
        static bool OneReference(object endpoint) {
            var parameters=At(endpoint,"supported_parameters");
            var references=At(parameters,"input_references");
            var formats=At(parameters,"output_format");
            var values=Items(At(formats,"values")??formats);
            return references!=null&&Amount(At(references,"min"))<=1&&Amount(At(references,"max"))>=1&&
                (formats==null||values.Contains("png")||values.Contains("jpeg"));
        }
        public static bool ModelId(string id) {
            return id!=null&&Regex.IsMatch(id,@"\A[a-zA-Z0-9][a-zA-Z0-9._-]*/[a-zA-Z0-9][a-zA-Z0-9._:-]*\z");
        }
        static async Task<string> CheckEndpoint(Model model,string provider,string key,CancellationToken cancel) {
            var path=(model.ImagesApi?"images/models/":"models/")+model.Id+"/endpoints";
            var data=await Send(path,key,null,20,cancel).ConfigureAwait(false);
            var record=model.ImagesApi?data:At(data,"data");
            var matching=Items(At(record,"endpoints")).Where(e=>string.Equals(provider,
                At(e,model.ImagesApi?"provider_tag":"tag") as string,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(model.ImagesApi)matching=matching.Where(OneReference).ToArray();
            else {
                var architecture=At(record,"architecture");
                if(!Items(At(architecture,"input_modalities")).Contains("image")||
                    (model.Text&&!Items(At(architecture,"output_modalities")).Contains("text"))||
                    !Items(At(architecture,"output_modalities")).Contains("image"))matching=new object[0];
            }
            if(!object.Equals(At(record,"id"),model.Id)||matching.Length==0)throw new RouterError(L.Get("Modèle incompatible avec ce fournisseur. Vérifiez le modèle et le provider_tag."));
            if(!model.ImagesApi)return null;
            var formats=At(At(matching[0],"supported_parameters"),"output_format");
            return formats==null?null:Items(At(formats,"values")??formats).Contains("png")?"png":"jpeg";
        }
        public static async Task<decimal?> LookupCost(string id,string key,CancellationToken token) {
            try {
                var generation=await Send("generation?id="+Uri.EscapeDataString(id),key,null,4,token).ConfigureAwait(false);
                var cost=Amount(At(At(generation,"data"),"total_cost"));
                return cost<0?null:cost;
            } catch(Exception){return null;}
        }
        public static async Task<List<Model>> Models(string key,CancellationToken cancel=default(CancellationToken)) {
            var chat=ChatModels(key,cancel);
            var images=ImageModels(key,cancel);
            try {await Task.WhenAll(chat,images);}
            catch(IOException) {}
            cancel.ThrowIfCancellationRequested();
            if(chat.IsFaulted&&images.IsFaulted)await chat;
            var entries = new List<Model>();
            if(images.Status==TaskStatus.RanToCompletion)entries.AddRange(images.Result);
            if(chat.Status==TaskStatus.RanToCompletion)entries.AddRange(chat.Result);
            return entries.Where(model=>ModelId(model.Id)&&!string.IsNullOrWhiteSpace(model.Name)).GroupBy(model=>model.Id).Select(group=>group.First())
                .OrderBy(model=>model.Name).ToList();
        }
        public static async Task<Photo> Edit(Photo photo, string prompt, string key, string provider, Model model, Entry entry, CancellationToken token = default(CancellationToken), bool requireZdr = true) {
            if(!Local.ValidProvider(provider)||model==null||!ModelId(model.Id)||string.IsNullOrWhiteSpace(prompt)||
                string.IsNullOrWhiteSpace(key)||photo==null||photo.Bytes==null||photo.Bytes.Length==0)
                throw new RouterError(L.Get("Vérifiez la clé, le fournisseur et le modèle."));
            var format=await CheckEndpoint(model,provider,key,token).ConfigureAwait(false);
            var source = new {type="image_url",image_url=new {url="data:image/jpeg;base64,"+Convert.ToBase64String(photo.Bytes)}};
            var routing = new {only=new[]{provider},allow_fallbacks=false,zdr=requireZdr,data_collection="deny"};
            Dictionary<string,object> data;
            string encoded;
            if(model.ImagesApi) {
                var arguments=new Dictionary<string,object> {{"model",model.Id},{"prompt",prompt},{"input_references",new[]{source}},
                    {"response_format","b64_json"},{"provider",routing}};
                if(format!=null)arguments["output_format"]=format;
                data=await Send("images",key,arguments,150,token,entry).ConfigureAwait(false);
                encoded=Convert.ToString(At(Items(At(data,"data")).FirstOrDefault(),"b64_json"));
            } else {
                data = await Send("chat/completions", key, new {
                    model=model.Id, modalities=model.Text ? new[]{"image","text"} : new[]{"image"},
                    messages=new[]{new {role="user",content=new object[]{new {type="text",text=prompt},source}}},
                    provider=routing
                },150,token,entry).ConfigureAwait(false);
                object message = At(Items(At(data,"choices")).FirstOrDefault(),"message");
                object image = Items(At(message,"images")).FirstOrDefault();
                string url = Convert.ToString(At(At(image,"image_url"),"url"));
                int comma = url.IndexOf(',');
                encoded = comma>=0&&url.StartsWith("data:image/")&&url.Substring(0,comma).EndsWith(";base64") ? url.Substring(comma+1) : "";
            }
            entry.Cost = Amount(At(At(data,"usage"),"cost"));
            if(entry.Cost<0)entry.Cost=null;
            if (encoded.Length==0 || encoded.Length>65000000)
                throw L.Known(new IOException(L.Get("Le fournisseur n’a renvoyé aucune image exploitable.")));
            // Once the response body has arrived, a late cancellation must not discard its image.
            try {
                var bytes=Convert.FromBase64String(encoded);
                using (var bitmap = Pictures.BitmapOf(bytes)) {
                    bool png=bytes.Length>4&&bytes[0]==137&&bytes[1]==80;
                    bool jpg=bytes.Length>4&&bytes[0]==255&&bytes[1]==216;
                    return new Photo {Name=L.Get("Portrait transformé"),Bytes=Pictures.Encode(bitmap),SourceBytes=png||jpg?bytes:null,SourcePng=png};
                }
            } catch (InvalidDataException) { throw L.Known(new IOException(L.Get("L’image renvoyée par le fournisseur est illisible."))); }
            catch (ArgumentException) { throw L.Known(new IOException(L.Get("L’image renvoyée par le fournisseur est illisible."))); }
            catch (FormatException) { throw L.Known(new IOException(L.Get("L’image renvoyée par le fournisseur est illisible."))); }
        }
    }
}
