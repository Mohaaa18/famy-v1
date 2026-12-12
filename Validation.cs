using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Famy {
    static class Validation {
        internal static bool Prepare(string mode,string folder) {
            try {
                Directory.CreateDirectory(folder);
                Local.CheckFolder(folder);
                if(!Directory.EnumerateFileSystemEntries(folder).Any())return true;
                return mode=="--verify"&&File.Exists(Path.Combine(folder,"core.ok"))&&!File.Exists(Path.Combine(folder,"01-accueil.png"));
            } catch(Exception){return false;}
        }
        static string Failure(Exception error) {
            return error is InvalidOperationException&&error.TargetSite!=null&&error.TargetSite.Name=="Require"?
                error.Message:error.GetType().Name+" · 0x"+error.HResult.ToString("X8");
        }
        internal sealed class Offline : HttpMessageHandler {
            public int Requests;
            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel) {
                Interlocked.Increment(ref Requests);
                throw new InvalidOperationException("Requête inattendue hors simulation du transport.");
            }
        }
        internal static readonly Offline Blocker=new Offline();
        internal const string FixtureKey="test-credential-only";
        internal static void Require(bool expected,string message) {
            if(!expected)throw new InvalidOperationException(message);
        }
        static void Log(string folder,string text) {File.AppendAllText(Path.Combine(folder,"validation.log"),text+Environment.NewLine);}
        public static int VirtualPrint(string folder) {
            Directory.CreateDirectory(folder);
            try{
                string printer=BoothPrint.Printers().FirstOrDefault(name=>name=="Microsoft Print to PDF");
                Require(printer!=null,"La file virtuelle Microsoft Print to PDF est indisponible.");
                var photo=Pictures.Load(Path.Combine(Local.Assets,"illustrations","paris.jpg"));
                try {
                    BoothPrint.Print(photo,"FAMY non-existing test printer","A4",1);
                    throw new InvalidOperationException("Imprimante invalide acceptée.");
                } catch(IOException error){Require(error.Message.Contains("introuvable"),"Erreur imprimante inexploitable.");}
                foreach(string paper in new[]{"A4","10x15"}) {
                    string pdf=Path.Combine(folder,"verification-"+paper+".pdf");
                    var printPhoto=photo;
                    if(paper=="A4")using(var bitmap=Pictures.BitmapOf(photo.Bytes)) {
                        bitmap.RotateFlip(System.Drawing.RotateFlipType.Rotate90FlipNone);
                        printPhoto=new Photo {Bytes=Pictures.Encode(bitmap)};
                    }
                    string status=BoothPrint.Print(printPhoto,printer,paper,2,pdf);
                    for(int i=0;i<60&&!File.Exists(pdf);i++)Thread.Sleep(250);
                    Require(File.Exists(pdf)&&new FileInfo(pdf).Length>1000,"Sortie virtuelle manquante pour "+paper);
                    Require(System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(pdf),0,4)=="%PDF","Sortie non PDF.");
                    string contents=System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(pdf));
                    var pages=System.Text.RegularExpressions.Regex.Matches(contents,@"/Type\s*/Page\b");
                    var boxes=System.Text.RegularExpressions.Regex.Matches(contents,@"/MediaBox\s*\[\s*0(?:\.0+)?\s+0(?:\.0+)?\s+([\d.]+)\s+([\d.]+)");
                    Require(pages.Count==2&&boxes.Count==2,"Deux pages PDF attendues.");
                    foreach(System.Text.RegularExpressions.Match box in boxes) {
                        double w=double.Parse(box.Groups[1].Value,System.Globalization.CultureInfo.InvariantCulture);
                        double h=double.Parse(box.Groups[2].Value,System.Globalization.CultureInfo.InvariantCulture);
                        Require(paper=="A4"?Math.Abs(w-595)<3&&Math.Abs(h-842)<3:Math.Abs(w-429)<7&&Math.Abs(h-286)<6,"Dimensions ou orientation PDF.");
                    }
                    Log(folder,"OK sortie Microsoft Print to PDF "+paper+", deux pages et orientation vérifiées · "+status);
                }
                return 0;
            }catch(Exception error){Log(folder,"ÉCHEC impression virtuelle "+Failure(error));return 1;}
        }
        public static int Core(string folder) {
            Directory.CreateDirectory(folder);
            try{
                Local.Root=Path.Combine(folder,"Data");
                Directory.CreateDirectory(Local.Photos);
                VerifySettings();
                VerifyStorage(folder);
                Log(folder,"OK migration, protection des réglages, écritures concurrentes et purge sélective");
                Log(folder,"OK persistance des paramètres");
                var styles=Local.Catalogue();
                var photo=VerifyPictures(folder,styles);
                Log(folder,"OK "+styles.Count+" visuels et prompts, JPEG/PNG, paysage/portrait, EXIF, haute résolution, fichier volumineux et corrompu, exports atomiques");
                VerifyInbox(folder,styles);
                Log(folder,"OK surveillance, reprise après arrêt, captures successives, groupe partiel, doublons, changement de dossier, dossier inaccessible");
                VerifyRouter(photo,styles).GetAwaiter().GetResult();
                Log(folder,"OK requêtes OpenRouter simulées pour "+styles.Count+" styles, résolution des modèles, erreurs HTTP et réseau, délai, annulation et coûts");
                File.WriteAllText(Path.Combine(folder,"core.ok"),"FAMY");
                return 0;
            } catch(Exception error){Log(folder,"ÉCHEC "+Failure(error));return 1;}
        }
        static void VerifySettings() {
            var settings=new Settings {Input="C:\\Événement test\\Originaux",Printer="Microsoft Print to PDF",Simulation=false,Retention=4,Model="test/images"};
            settings.Prompts.Add("astronaute","Example prompt");
            settings.Variants.Add("prince","test/chat");
            Local.Write("settings.json",settings);
            var restored=Local.LoadSettings();
            Require(restored.Input==settings.Input&&restored.Printer==settings.Printer&&restored.Prompts["astronaute"]=="Example prompt"&&
                restored.Retention==4&&restored.Model=="test/images"&&restored.Variants["prince"]=="test/chat","Persistance des paramètres.");
            try {Local.StoreKey("  "+FixtureKey+"  ",false);}
            catch(IOException error) {
                if(!error.Message.Contains("DPAPI"))throw;
                File.WriteAllBytes(Path.Combine(Local.Root,"router.dpapi"),new byte[]{9,3,7});
                Local.StoreKey("   ",false);
                Require(File.ReadAllBytes(Path.Combine(Local.Root,"router.dpapi")).SequenceEqual(new byte[]{9,3,7}),"Une clé vide a écrasé le fichier.");
                try{var ignored=Local.Key;throw new InvalidOperationException("Un blob DPAPI invalide a été accepté.");}
                catch(IOException unreadable){Require(unreadable.Message.Contains("illisible"),"Le statut de clé illisible est incorrect.");}
                Local.StoreKey("",true);Require(!Local.HasKey,"Suppression explicite échouée.");
                Log(Path.GetDirectoryName(Local.Root),"LIMITATION DPAPI CurrentUser indisponible sur ce profil de test. Protection échouée sans texte clair, fichier illisible, vide sans écrasement et suppression explicite vérifiés.");
                return;
            }
            string path=Path.Combine(Local.Root,"router.dpapi");
            byte[] encrypted=File.ReadAllBytes(path);
            Require(Local.Key==FixtureKey&&!System.Text.Encoding.UTF8.GetString(encrypted).Contains(FixtureKey),"La clé doit être chiffrée.");
            Local.StoreKey("   ",false);
            Require(encrypted.SequenceEqual(File.ReadAllBytes(path))&&Local.Key==FixtureKey,"Une valeur vide a modifié la clé.");
            Local.StoreKey("replacement-fixture",false);
            Require(Local.Key=="replacement-fixture","Échec du remplacement DPAPI.");
            Local.StoreKey("",true);Require(!Local.HasKey,"Échec de suppression de la clé.");
            var unreadableBlob=new byte[]{9,3,7};
            File.WriteAllBytes(path,unreadableBlob);
            try {var ignored=Local.Key;throw new InvalidOperationException("DPAPI a accepté le fichier invalide.");}
            catch(IOException){}
            Require(File.ReadAllBytes(path).SequenceEqual(unreadableBlob),"DPAPI a supprimé la clé illisible.");
            Local.StoreKey(FixtureKey,false);
            Local.TestEnvironmentKey="synthetic";
            Require(Local.Key==Local.TestEnvironmentKey,"Priorité de l’environnement sur le fichier chiffré.");
            Local.TestEnvironmentKey="";
            Log(Path.GetDirectoryName(Local.Root),"OK DPAPI, vide sans écrasement, remplacement et suppression explicite");
        }
        static void VerifyStorage(string folder) {
            var root=Local.Root;
            try {
                Local.Root=Path.Combine(folder,"isolation");
                Directory.CreateDirectory(Local.Photos);
                var path=Path.Combine(Local.Root,"settings.json");
                Local.TestEnvironmentKey="synthetic";
                Require(Local.Key==Local.TestEnvironmentKey,"Priorité de l’environnement.");
                Local.TestEnvironmentKey="";
                var salt=Local.Salt();
                var protectedSettings=new Settings {Kiosk=true,PinHash=Local.HashPin("123456",salt),PinSalt=salt};
                Local.Write("settings.json",protectedSettings);
                var valid=File.ReadAllText(path);
                Require(Local.LoadSettings().Kiosk,"Kiosque non restauré.");
                using(var held=File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read)) {
                    try {Local.Write("settings.json",new Settings());throw new InvalidOperationException("Remplacement sans accès.");}
                    catch(IOException){}
                    catch(UnauthorizedAccessException){}
                }
                Require(File.ReadAllText(path)==valid&&!Directory.EnumerateFiles(Local.Root,"*.tmp").Any(),"Écriture interrompue.");
                foreach(var invalid in new[]{"null","{","{}",valid.Replace("\"Kiosk\":true","\"Kiosk\":false,\"Kiosk\":true"),valid.Replace("\"Kiosk\":true","\"Kiosk\":null"),
                    valid.Replace(protectedSettings.PinHash,""),valid.Replace("\"Retention\":0","\"Retention\":-1"),
                    valid.Replace("\"RequireZdr\":true","\"RequireZdr\":null")}) {
                    File.WriteAllText(path,invalid);
                    try {Local.LoadSettings();throw new InvalidOperationException("Réglages invalides acceptés.");}catch(IOException){}
                    Require(File.ReadAllText(path)==invalid,"Réglages défectueux écrasés.");
                }
                File.Delete(path);
                try {Local.LoadSettings();throw new InvalidOperationException("Suppression des réglages non détectée.");}catch(IOException){}
                var legacy=@"{""Simulation"":false,""Kiosk"":false,""PinSalt"":"""",""PinHash"":"""",""AdultProvider"":""approved"",""MinorProvider"":"""",""Retention"":0,""Prompts"":null,""Variants"":null}";
                File.WriteAllText(path,legacy);
                var migrated=Local.LoadSettings();
                Require(migrated.AdultProvider=="approved"&&!migrated.RequireZdr&&migrated.Prompts!=null&&migrated.Variants!=null,"Migration adulte.");
                File.WriteAllText(path,legacy.Replace("\"MinorProvider\":\"\"","\"MinorProvider\":\"other\""));
                Require(Local.LoadSettings().AdultProvider==""&&Local.LoadSettings().RequireZdr,"Migration ambiguë.");
                File.WriteAllText(path,legacy.Replace("\"MinorProvider\":\"\"","\"MinorProvider\":\"approved\""));
                Require(Local.LoadSettings().RequireZdr,"Politique ZDR affaiblie.");
                Parallel.For(0,8,i=>Local.Write("history.json",new[]{i}));
                Require(Local.Read("history.json",new int[0],items=>items.Length==1).Length==1,"Écritures concurrentes.");
                File.WriteAllText(Path.Combine(Local.Root,"history.json"),"null");
                Require(Local.Read("history.json",new Entry[0],items=>true).Length==0&&Directory.GetFiles(Local.Root,"history.json.*.invalid").Length==1,"Historique invalide perdu.");
                string old=Path.Combine(Local.Photos,"FAMY-"+Guid.NewGuid().ToString("N")+".jpg");
                string outside=Path.Combine(Local.Root,"FAMY-copy-"+Guid.NewGuid().ToString("N")+".jpg");
                File.WriteAllText(old,"fixture");File.WriteAllText(outside,"fixture");
                var generated=new Photo {Bytes=new byte[]{0,1,2}};
                Local.Keep(generated);Local.Keep(generated);
                var copies=Directory.GetFiles(Local.Photos,"FAMY-copy-*.jpg");
                foreach(var copy in copies)File.SetLastWriteTimeUtc(copy,DateTime.UtcNow.AddDays(-4));
                Local.Purge(0,false);
                Require(copies.All(File.Exists),"0 a déclenché une suppression.");
                using(var held=File.OpenRead(copies[0])) {
                    try {Local.Purge(1,false);throw new InvalidOperationException("Fichier verrouillé sans avertissement.");}catch(IOException){}
                    Require(File.Exists(copies[0])&&!File.Exists(copies[1]),"Purge interrompue par un verrou.");
                }
                Local.Purge(0,true);
                Require(File.Exists(outside)&&File.Exists(old)&&!copies.Any(File.Exists),"Périmètre de purge incorrect.");
            } finally {Local.Root=root;Local.TestEnvironmentKey="";}
        }
        static Photo VerifyPictures(string folder,List<Style> styles) {
            Require(styles.Count==24&&styles.GroupBy(style=>style.category).Select(group=>group.Count()).SequenceEqual(new[]{9,3,5,7}),"Modes ou catégories manquants.");
            Require(styles.Select(style=>style.id).Distinct().Count()==styles.Count&&styles.Select(style=>style.prompt).Distinct().Count()==styles.Count&&
                styles.Select(style=>style.image).Distinct().Count()==styles.Count,"Identifiants, prompts ou visuels en double.");
            foreach(var style in styles)Require(Pictures.Load(Path.Combine(Local.Assets,style.image)).Bytes.Length>1000&&style.prompt.Length>300,"Mode incomplet.");
            var input=Path.Combine(folder,"Événement à Paris");
            Directory.CreateDirectory(input);
            string jpeg=Path.Combine(input,"portrait paysage.jpeg");
            File.Copy(Path.Combine(Local.Assets,styles[1].image),jpeg,true);
            try {Local.CheckExport(input,Path.Combine(input,"inner","..","loop.jpg"));throw new InvalidOperationException("Boucle LumaBooth.");}
            catch(IOException){}
            try {Local.CheckExport(input,Path.Combine(Local.Photos,"export.jpg"));throw new InvalidOperationException("Export dans la purge.");}
            catch(IOException){}
            var photo=Pictures.Load(jpeg);
            string originalHash=Local.Hash(File.ReadAllBytes(jpeg));
            string jpg=Path.Combine(input,"export.jpg"),png=Path.Combine(input,"export.png");
            Pictures.Export(photo,jpg,false,false);Pictures.Export(photo,png,true);
            Require(Local.Hash(File.ReadAllBytes(jpg))==originalHash,"Export original JPEG dégradé.");
            Require(Pictures.Load(png).SourcePng,"Export PNG invalide.");
            try{Pictures.Export(photo,jpg,false);throw new InvalidOperationException("Écrasement d’un export.");}catch(IOException){}
            Require(Local.Hash(File.ReadAllBytes(jpeg))==originalHash,"Fichier original modifié.");
            string exif=Path.Combine(input,"rotation EXIF.jpg");
            var original=File.ReadAllBytes(jpeg);
            var exifTag=new byte[]{0xFF,0xE1,0,34,69,120,105,102,0,0,73,73,42,0,8,0,0,0,1,0,0x12,1,3,0,1,0,0,0,6,0,0,0,0,0,0,0};
            File.WriteAllBytes(exif,original.Take(2).Concat(exifTag).Concat(original.Skip(2)).ToArray());
            var rotated=Pictures.Load(exif);
            using(var bitmap=Pictures.BitmapOf(rotated.Bytes))Require(bitmap.Height>bitmap.Width,"Orientation EXIF 6 ignorée.");
            string shared=Path.Combine(input,"partage.jpg");
            Pictures.Export(rotated,shared,false);
            using(var pixels=System.Drawing.Image.FromFile(shared))
                Require(pixels.Height>pixels.Width&&!pixels.PropertyIdList.Contains(0x112),"EXIF de partage non retiré.");
            using(var stream=new MemoryStream(rotated.Bytes))
            using(var pixels=System.Drawing.Image.FromStream(stream))
                Require(!pixels.PropertyIdList.Contains(0x112),"EXIF encore présent dans la requête.");
            using(var crop=Pictures.Crop(rotated,"A4"))Require(crop.Width==2480&&crop.Height==3508,"A4 portrait incorrect.");
            using(var crop=Pictures.Crop(photo,"10x15"))Require(crop.Width==1772&&crop.Height==1181,"10 × 15 paysage incorrect.");
            string large=Path.Combine(input,"haute résolution.png");
            using(var high=new System.Drawing.Bitmap(6000,4000))
            using(var graphics=System.Drawing.Graphics.FromImage(high)){
                graphics.Clear(System.Drawing.Color.LightSeaGreen);File.WriteAllBytes(large,Pictures.Encode(high,true));
            }
            var highPhoto=Pictures.Load(large);
            using(var reduced=Pictures.BitmapOf(highPhoto.Bytes))Require(reduced.Width==4096&&reduced.Height>2600,"Ratio haute résolution incorrect.");
            string oversized=Path.Combine(input,"trop lourd.jpg");
            using(var sparse=File.Create(oversized))sparse.SetLength(60000001);
            try{Pictures.Load(oversized);throw new InvalidOperationException("Image trop volumineuse acceptée.");}catch(InvalidDataException){}
            File.Delete(oversized);
            string corrupt=Path.Combine(input,"corrompu.jpg");
            File.WriteAllBytes(corrupt,new byte[]{255,216,1,2});
            try{Pictures.Load(corrupt);throw new InvalidOperationException("JPEG corrompu accepté.");}catch(InvalidDataException){}
            var bad=File.ReadAllBytes(png);
            bad[16]=1;
            try {using(Pictures.BitmapOf(bad))throw new InvalidOperationException("Dimensions excessives acceptées.");}
            catch(InvalidDataException){}
            try {using(Pictures.BitmapOf(bad.Take(30).ToArray()))throw new InvalidOperationException("PNG incomplet accepté.");}
            catch(InvalidDataException){}
            return photo;
        }
        static void VerifyInbox(string folder,List<Style> styles) {
            string dir=Path.Combine(folder,"LumaBooth fermé"),next=Path.Combine(folder,"Nouvel événement");
            Directory.CreateDirectory(dir);Directory.CreateDirectory(next);
            foreach(string broken in new[]{"{","null","{\"Pending\":null}","{\"Pending\":[\"../secret.jpg\"]}"}) {
                File.WriteAllText(Path.Combine(Local.Root,"inbox.json"),broken);
                Require(new CaptureInbox().Count==0,"File corrompue non réinitialisée.");
            }
            Require(Directory.GetFiles(Local.Root,"inbox.json.*.invalid").Length==4,"Files corrompues non conservées.");
            var inbox=new CaptureInbox();inbox.Scan(dir);
            var files=styles.Take(3).Select(style=>File.ReadAllBytes(Path.Combine(Local.Assets,style.image))).ToArray();
            string first=Path.Combine(dir,"1.jpg"),second=Path.Combine(dir,"2.jpg");
            File.WriteAllBytes(first,files[0].Take(files[0].Length/2).ToArray());
            File.WriteAllBytes(Path.Combine(dir,"FAMY-"+Guid.NewGuid().ToString("N")+".jpg"),files[2]);
            Thread.Sleep(1450);inbox.Scan(dir);inbox.Scan(dir);Require(inbox.Count==0,"Capture incomplète acceptée.");
            using(var append=new FileStream(first,FileMode.Append))append.Write(files[0],files[0].Length/2,files[0].Length-files[0].Length/2);
            File.WriteAllBytes(second,files[1]);File.WriteAllBytes(Path.Combine(dir,"doublon.jpg"),files[1]);
            Thread.Sleep(1450);inbox=new CaptureInbox();inbox.Scan(dir);inbox.Scan(dir);
            Require(inbox.Count==2,"Reprise de la file ou exclusion des doublons incorrecte.");
            Require(inbox.Take(dir,false).Name=="1.jpg"&&inbox.Take(dir,false).Name=="2.jpg","Ordre de la file de captures incorrect.");
            Require(inbox.Take(dir,true)==null,"La recherche a repris une capture consommée.");
            using(var held=File.OpenRead(Path.Combine(Local.Root,"inbox.json"))) {
                string locked=Path.Combine(dir,"3.jpg");
                File.WriteAllBytes(locked,files[2]);File.SetLastWriteTimeUtc(locked,DateTime.UtcNow.AddSeconds(-3));
                inbox.Scan(dir);inbox.Scan(dir);
                Require(inbox.WriteFailed&&inbox.Take(dir,false).Name=="3.jpg","Réception bloquée par un verrou sur la file.");
            }
            inbox.Scan(dir);
            Require(!inbox.WriteFailed&&inbox.Count==0,"File non rétablie après déverrouillage.");
            Require(inbox.Take(dir,true,DateTime.UtcNow,true)!=null,"Reprise opérateur indisponible.");
            inbox.Scan(next);Require(inbox.Count==0,"Les captures n’ont pas été séparées par événement.");
            try{inbox.Scan(Path.Combine(folder,"absent"));throw new InvalidOperationException("Dossier inaccessible ignoré.");}catch(DirectoryNotFoundException){}
        }
        static async Task VerifyRouter(Photo photo,List<Style> styles) {
            var handler=new MockRouter(photo);
            var previous=Router.Client;
            using(var client=new HttpClient(handler){BaseAddress=new Uri("https://openrouter.ai/api/v1/")}) {
                Router.Client=client;
                try {
                    var models=await Router.Models(FixtureKey).ConfigureAwait(false);
                    Require(models.Count==2&&models.Any(model=>model.ImagesApi)&&models.Any(model=>!model.ImagesApi),"Filtrage OpenRouter.");
                    for(int i=0;i<styles.Count;i++){
                        handler.ExpectedPrompt=styles[i].prompt;
                        var entry=new Entry();
                        var output=await Router.Edit(photo,styles[i].prompt,FixtureKey,"approved",models[i%2],entry).ConfigureAwait(false);
                        if(entry.Cost==null)entry.Cost=await Router.LookupCost(entry.GenerationId,FixtureKey,CancellationToken.None);
                        Require(output.Bytes.Length>1000&&entry.Cost==.012m,"Coût ou réponse image incorrecte.");
                    }
                    Require(handler.GenerationCalls==styles.Count,"Un autre appel de génération a été émis.");
                    handler.ExpectedZdr=false;
                    foreach(var model in models)
                        await Router.Edit(photo,handler.ExpectedPrompt,FixtureKey,"approved",model,new Entry(),requireZdr:false).ConfigureAwait(false);
                    Require(handler.GenerationCalls==styles.Count+models.Count,"Le routage adulte n’a pas été vérifié sur les deux API.");
                    handler.ExpectedZdr=true;
                    Require((await Router.CheckKey(FixtureKey).ConfigureAwait(false)).Contains("valide"),"Test de connexion simulé.");
                    foreach(var code in new[]{302,400,401,402,403,404,429,500,502,503}) {
                        handler.Status=code;
                        try{await Router.CheckKey(FixtureKey).ConfigureAwait(false);throw new InvalidOperationException("Statut HTTP ignoré.");}
                        catch(RouterError error){Require(error.Status==code,"Statut HTTP perdu.");}
                    }
                    handler.Status=0;
                    int requests=handler.Requests;
                    foreach(string missing in new[]{""," "}) {
                        try {await Router.Edit(photo,handler.ExpectedPrompt,missing,"approved",models[0],new Entry());throw new InvalidOperationException("Clé absente.");}
                        catch(RouterError){}
                    }
                    Require(handler.Requests==requests,"Requête envoyée sans clé.");
                    handler.ErrorMode="offline";
                    try{await Router.CheckKey(FixtureKey).ConfigureAwait(false);throw new InvalidOperationException("Réseau indisponible ignoré.");}
                    catch(RouterError error){Require(error.Message.Contains("connexion"),"Erreur réseau inexploitable.");}
                    handler.ErrorMode="timeout";
                    try{await Router.CheckKey(FixtureKey).ConfigureAwait(false);throw new InvalidOperationException("Délai ignoré.");}
                    catch(RouterError error){Require(error.Message.Contains("Délai"),"Erreur de délai inexploitable.");}
                    int before=handler.GenerationCalls;
                    handler.ErrorMode="";
                    foreach(var model in models) {
                        try {await Router.Edit(photo,handler.ExpectedPrompt,FixtureKey,"other",model,new Entry());throw new InvalidOperationException("Fournisseur incompatible.");}
                        catch(RouterError){}
                    }
                    Require(before==handler.GenerationCalls,"Photo envoyée à un fournisseur incompatible.");
                    handler.ErrorMode="timeout";
                    var uncertain=new Entry();
                    try {await Router.Edit(photo,handler.ExpectedPrompt,FixtureKey,"approved",models[0],uncertain);throw new InvalidOperationException("Délai de génération ignoré.");}
                    catch(RouterError){}
                    Require(uncertain.Submitted&&uncertain.Cost==null&&handler.GenerationCalls==before+1,"Facturation ou nouvelle tentative incorrecte.");
                    handler.ErrorMode="slow";
                    using(var cancellation=new CancellationTokenSource(90)) {
                        try{await Router.Edit(photo,handler.ExpectedPrompt,FixtureKey,"approved",models[0],new Entry(),cancellation.Token).ConfigureAwait(false);throw new InvalidOperationException("Annulation ignorée.");}
                        catch(OperationCanceledException){}
                    }
                    foreach(string mode in new[]{"invalid","empty","corrupt"}) {
                        handler.ErrorMode=mode;
                        try{await Router.Edit(photo,handler.ExpectedPrompt,FixtureKey,"approved",models[0],new Entry()).ConfigureAwait(false);throw new InvalidOperationException("Réponse défectueuse acceptée.");}
                        catch(IOException){}
                    }
                } finally {Router.Client=previous;}
            }
        }
        internal sealed class MockRouter:HttpMessageHandler {
            readonly string image;
            public string ExpectedPrompt,ErrorMode,ExpectedProvider="approved";
            public int Status,GenerationCalls,KeyCalls,Requests,CostCalls;
            public CancellationTokenSource CancelCost;
            public bool ExpectedZdr=true;
            public MockRouter(Photo photo){image=Convert.ToBase64String(photo.Bytes);}
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel) {
                Interlocked.Increment(ref Requests);
                Require(request.RequestUri.Host=="openrouter.ai"&&request.RequestUri.Scheme=="https"&&request.Headers.Authorization.Scheme=="Bearer"&&request.Headers.Authorization.Parameter==FixtureKey,"Transport ou authentification incorrecte.");
                string path=request.RequestUri.AbsolutePath,json;
                // Images exposes endpoints at the root. Chat wraps the model in data.
                if(path.EndsWith("/endpoints")) {
                    string body=path.Contains("/images/models/")?
                        @"{""id"":""test/images"",""endpoints"":[{""provider_tag"":""approved"",""supported_parameters"":{""input_references"":{""type"":""range"",""min"":0,""max"":14},""output_format"":{""type"":""enum"",""values"":[""png"",""jpeg""]}}}]}":
                        @"{""data"":{""id"":""test/chat"",""architecture"":{""input_modalities"":[""text"",""image""],""output_modalities"":[""text"",""image""]},""endpoints"":[{""tag"":""approved"",""status"":0}]}}";
                    return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(body)};
                }
                if(request.Method==HttpMethod.Post)Interlocked.Increment(ref GenerationCalls);
                if(Status!=0)return new HttpResponseMessage((HttpStatusCode)Status){Content=new StringContent("{\"error\":{\"code\":"+Status+"}}")};
                if(ErrorMode=="offline")throw new HttpRequestException();
                if(ErrorMode=="timeout")throw new TaskCanceledException();
                if(ErrorMode=="slow")await Task.Delay(15000,cancel).ConfigureAwait(false);
                if(path.EndsWith("/images/models"))json="{\"data\":[{\"id\":\"test/images\",\"name\":\"Image\",\"supported_parameters\":{\"input_references\":{\"type\":\"range\",\"min\":0,\"max\":1}}},{\"id\":\"test/no-reference\"}]}";
                else if(path.EndsWith("/models"))json="{\"data\":[{\"id\":\"test/chat\",\"name\":\"Chat\",\"architecture\":{\"input_modalities\":[\"image\"],\"output_modalities\":[\"image\",\"text\"]}},{\"id\":\"test/vision\",\"architecture\":{\"input_modalities\":[\"image\"],\"output_modalities\":[\"text\"]}}]}";
                else if(path.EndsWith("/key")){Interlocked.Increment(ref KeyCalls);json="{\"data\":{\"limit_remaining\":12}}";}
                else if(path.EndsWith("/generation")){
                    Interlocked.Increment(ref CostCalls);
                    if(CancelCost!=null){CancelCost.Cancel();cancel.ThrowIfCancellationRequested();}
                    if(ErrorMode=="cost")throw new HttpRequestException();
                    if(ErrorMode=="slow-cost")await Task.Delay(1700,cancel).ConfigureAwait(false);
                    json="{\"data\":{\"total_cost\":0.012}}";
                } else {
                    string incoming=await request.Content.ReadAsStringAsync().ConfigureAwait(false);
                    Require(incoming.Contains(Local.Json.Serialize(ExpectedPrompt))&&incoming.Contains(image),"Le prompt ou le portrait ne correspond pas au mode.");
                    Require(incoming.Contains("\"zdr\":"+(ExpectedZdr?"true":"false"))&&incoming.Contains("\"only\":["+Local.Json.Serialize(ExpectedProvider)+"]")&&
                        incoming.Contains("\"allow_fallbacks\":false")&&incoming.Contains("\"data_collection\":\"deny\""),"Routage invalide.");
                    if(path.EndsWith("/images"))Require(incoming.Contains("\"input_references\":[{\"type\":\"image_url\"")&&
                        incoming.Contains("\"response_format\":\"b64_json\"")&&incoming.Contains("\"output_format\":\"png\""),"Contrat Images incorrect.");
                    else Require(path.EndsWith("/chat/completions")&&incoming.Contains("\"messages\":[{\"role\":\"user\"")&&
                        incoming.Contains("\"modalities\":[\"image\",\"text\"]"),"Contrat Chat incorrect.");
                    if(ErrorMode=="invalid")json="<!doctype html>";
                    else if(ErrorMode=="empty")json="{\"usage\":{\"cost\":0.012}}";
                    else if(ErrorMode=="corrupt")json="{\"data\":[{\"b64_json\":\"AAAA\"}]}";
                    else if(path.EndsWith("/images"))json="{\"data\":[{\"b64_json\":\""+image+"\"}],\"usage\":{\"cost\":0.012}}";
                    else json="{\"id\":\"fixture\",\"choices\":[{\"message\":{\"images\":[{\"image_url\":{\"url\":\"data:image/jpeg;base64,"+image+"\"}}]}}]}";
                }
                return new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(json)};
            }
        }
        [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool AreDpiAwarenessContextsEqual(IntPtr a,IntPtr b);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
        internal static void CheckDpi(Booth window,string folder) {
            var hwnd=new System.Windows.Interop.WindowInteropHelper(window).Handle;
            Require(AreDpiAwarenessContextsEqual(GetWindowDpiAwarenessContext(hwnd),new IntPtr(-4)),"Le HWND n’est pas PerMonitorV2.");
            Log(folder,"OK contexte réel PerMonitorV2, DPI de la fenêtre lors de la vérification : "+GetDpiForWindow(hwnd));
        }
        public static int Desktop(Application app,string folder) {
            Directory.CreateDirectory(folder);
            Local.Root=Path.Combine(folder,"Data");
            Directory.CreateDirectory(Local.Photos);
            var window=new Booth(true,()=>FixtureKey);window.ShowInTaskbar=false;
            // Keep the real top-level HWND behind the user’s work during scripted capture.
            window.ShowActivated=false;window.Opacity=.01;
            int code=0;
            window.Loaded+=async(s,e)=>{
                try{await window.VerifyScreens(folder);Log(folder,"OK parcours WPF et captures");}
                catch(Exception error){Log(folder,"ÉCHEC WPF "+Failure(error));code=1;}
                finally{app.Shutdown(code);}
            };
            app.Run(window);return code;
        }
    }

    sealed partial class Booth {
        async Task Capture(string folder,string name,int dpi=96,int expectedWidth=0,int expectedHeight=0) {
            await Dispatcher.InvokeAsync(()=>root.UpdateLayout(),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            if(expectedWidth>0) {
                var target=new Size(expectedWidth*96d/dpi,expectedHeight*96d/dpi);
                root.Width=target.Width;root.Height=target.Height;
                root.Measure(target);root.Arrange(new Rect(target));root.UpdateLayout();
                root.Arrange(new Rect(target));
            }
            double w=root.ActualWidth,h=root.ActualHeight;
            int width=(int)Math.Round(w*dpi/96),height=(int)Math.Round(h*dpi/96);
            Validation.Require(expectedWidth==0||width==expectedWidth&&height==expectedHeight,"La capture a été limitée à "+width+" × "+height+
                " pour "+expectedWidth+" × "+expectedHeight+" (taille réglée : "+root.Width+" × "+root.Height+
                ", désirée : "+root.DesiredSize+", rendu : "+root.RenderSize+", parent : "+VisualTreeHelper.GetParent(root)+").");
            var image=new RenderTargetBitmap(width,height,dpi,dpi,PixelFormats.Pbgra32);
            image.Render(root);
            var encoder=new PngBitmapEncoder();encoder.Frames.Add(BitmapFrame.Create(image));
            using(var stream=File.Create(Path.Combine(folder,name+".png")))encoder.Save(stream);
        }
        static T FindControl<T>(DependencyObject from,string label) where T:DependencyObject {
            var control=from as T;
            if(control!=null&&AutomationProperties.GetName(control)==label)return control;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(from);i++) {
                var match=FindControl<T>(VisualTreeHelper.GetChild(from,i),label);
                if(match!=null)return match;
            }
            return null;
        }
        static Button FindButton(DependencyObject from,string label) {return FindControl<Button>(from,label);}
        async Task WaitForWork() {
            for(int i=0;i<100&&busy;i++)await Task.Delay(50);
            Validation.Require(!busy,"Le traitement de vérification ne se termine pas.");
        }
        async Task VerifyGenerationRequests(Photo photo,string folder) {
            settings.Simulation=false;settings.AdultProvider="";settings.RequireZdr=false;
            settings.Model="test/images";
            settings.Variants.Remove(RoyalStyleId);
            models=new List<Model>{
                new Model {Id="test/images",Name="Images",ImagesApi=true},
                new Model {Id="test/chat",Name="Chat",Text=true}
            };
            await Accept(photo);
            ShowCatalog();root.UpdateLayout();
            FindButton(root,"Footballeur").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            root.UpdateLayout();
            var consent=FindControl<ComboBox>(root,"Autorisation pour cette photo");
            var accept=FindControl<CheckBox>(root,"Autoriser l’envoi et les frais");
            var launch=FindButton(root,"Lancer");
            var mock=new Validation.MockRouter(photo);
            var transport=Router.Client;
            using(var client=new HttpClient(mock){BaseAddress=new Uri("https://openrouter.ai/api/v1/")}) {
                Router.Client=client;
                try {
                    Validation.Require(launch.IsEnabled&&consent==null&&accept==null,"Formulaire par photo encore présent.");
                    launch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Validation.Require(mock.Requests==0&&screen=="Catalogue","Requête sans fournisseur.");
                    settings.AdultProvider="approved";settings.Model="";
                    await StartGeneration();
                    Validation.Require(mock.Requests==0&&screen=="Catalogue","Requête sans modèle.");
                    settings.Model="test/images";
                    mock.ExpectedZdr=false;
                    foreach(var id in new[]{"footballeur","enseignant","cuisiniere"}) {
                        ShowCatalog();root.UpdateLayout();
                        var style=styles.Single(item=>item.id==id);
                        FindButton(root,style.name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        mock.ExpectedPrompt=style.prompt;
                        await VerifyLaunch(mock,style);
                    }

                    settings.RequireZdr=true;
                    ShowCatalog();root.UpdateLayout();
                    var royal=styles.Single(item=>item.id==RoyalStyleId);
                    FindButton(root,royal.name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    root.UpdateLayout();
                    mock.ExpectedZdr=true;
                    var expectedRoles=new[]{"Automatic","Prince for every subject","Princess for every subject"};
                    for(int i=0;i<expectedRoles.Length;i++) {
                        ShowCatalog();root.UpdateLayout();
                        var choice=FindControl<ComboBox>(root,"Rôle royal");
                        Validation.Require(choice!=null&&choice.IsVisible,"Le sélecteur royal est absent.");
                        choice.SelectedIndex=i;
                        mock.ExpectedPrompt=ResolvePrompt(royal);
                        Validation.Require(mock.ExpectedPrompt.StartsWith(royal.prompt+" Royal role: "+expectedRoles[i],StringComparison.Ordinal),
                            "Le choix royal ne correspond pas au prompt envoyé.");
                        if(i==2)await Capture(folder,"09-catalogue-prince-princesse");
                        await VerifyLaunch(mock,royal);
                    }

                    root.UpdateLayout();
                    int sent=mock.GenerationCalls;
                    var regenerate=FindButton(root,"Régénérer");
                    regenerate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    regenerate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await WaitForWork();
                    Validation.Require(mock.GenerationCalls==sent+1&&result!=null,"Régénération directe ou double clic.");
                    var saved=result;
                    mock.ErrorMode="timeout";await StartGeneration();
                    Validation.Require(result==saved&&screen=="Résultat"&&history[0].State.Contains("incertaine"),"Perte du résultat après délai.");
                    mock.ErrorMode="";
                    await VerifyResultFailures(photo,royal,mock,folder);
                    ShowOperator();selectSection("Comparateur");root.UpdateLayout();
                    foreach(var option in comparisonSelection)option.Item2.IsChecked=true;
                    mock.ExpectedPrompt=styles[0].prompt;
                    int before=mock.GenerationCalls;
                    var compare=FindButton(root,"Lancer la comparaison");
                    selectSection("OpenRouter");root.UpdateLayout();
                    var policy=FindControl<CheckBox>(root,"Exiger le routage ZDR");
                    policy.IsChecked=false;
                    selectSection("Comparateur");root.UpdateLayout();
                    compare.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Validation.Require(!busy&&mock.GenerationCalls==before,"Comparaison avec politique non enregistrée.");
                    policy.IsChecked=true;
                    compare.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Validation.Require(busy&&Application.Current.Windows.Count==1,"La comparaison n’a pas démarré directement.");
                    await WaitForWork();
                    Validation.Require(mock.GenerationCalls==before+2&&compareCards.Children.Count==2,"Requêtes de comparaison incorrectes.");

                    await Accept(photo);
                    Validation.Require(royalRole==RoyalRole.Automatic&&compareCards==null&&result==null,
                        "Les choix de la photo précédente ont été réutilisés.");
                } finally {Router.Client=transport;}
            }
            File.AppendAllText(Path.Combine(folder,"validation.log"),"OK clic WPF direct et progression, trois nouveaux styles, trois rôles royaux, comparaison, rejet sans modèle ou fournisseur, routage ZDR"+Environment.NewLine);
        }
        async Task VerifyResultFailures(Photo photo,Style style,Validation.MockRouter mock,string folder) {
            var chat=models.Single(m=>m.Text);
            string root=Local.Root;
            try {
                Local.Root=Path.Combine(folder,"write-failures");
                Directory.CreateDirectory(Local.Root);
                // Windows refuses file creation at the path of an existing directory.
                Directory.CreateDirectory(Path.Combine(Local.Root,"history.json"));
                File.WriteAllText(Local.Photos,"blocked");
                settings.Retention=1;
                mock.ErrorMode="cost";
                var item=await Generate(photo,style,chat,"approved",true,CancellationToken.None,Validation.FixtureKey);
                Validation.Require(item.Photo!=null&&item.Entry.Cost==null&&item.Entry.GenerationId=="fixture"&&
                    item.Entry.State=="Réussi"&&item.Warnings.Count==2,"Erreur accessoire devenue fatale.");
                Pictures.Export(item.Photo,Path.Combine(folder,"still-exportable.jpg"),false);
                retainPhoto=ignored=>{throw new UnauthorizedAccessException();};
                var refused=await Generate(photo,style,chat,"approved",true,CancellationToken.None,Validation.FixtureKey);
                Validation.Require(refused.Photo!=null&&refused.Error==null&&refused.Entry.State=="Réussi"&&refused.Warnings.Count==2,
                    "Refus Windows de conservation traité comme un échec global.");
                using(var crop=Pictures.Crop(item.Photo,"A4"))Validation.Require(crop.Width>1000,"Résultat non imprimable.");
            } finally {retainPhoto=Local.Keep;Local.Root=root;settings.Retention=0;mock.ErrorMode="";}
            using(var cancel=new CancellationTokenSource()) {
                mock.CancelCost=cancel;
                var item=await Generate(photo,style,chat,"approved",true,cancel.Token,Validation.FixtureKey);
                Validation.Require(cancel.IsCancellationRequested&&item.Photo!=null&&item.Entry.Cost==null&&item.Entry.State=="Réussi","Annulation tardive.");
                mock.CancelCost=null;
            }
            mock.ErrorMode="slow-cost";
            settings.Model=chat.Id;
            await StartGeneration();
            Validation.Require(screen=="Résultat"&&result.Entry.GenerationId=="fixture"&&!result.Entry.Cost.HasValue,"Affichage bloqué par le coût.");
            for(int i=0;i<60&&!result.Entry.Cost.HasValue;i++)await Task.Delay(50);
            Validation.Require(result.Entry.Cost==.012m,"Coût différé perdu.");
            mock.ErrorMode="";settings.Model="test/images";
            File.AppendAllText(Path.Combine(folder,"validation.log"),"OK résultat disponible malgré échecs de conservation, historique, coût, annulation et délai"+Environment.NewLine);
        }
        async Task VerifyLaunch(Validation.MockRouter mock,Style style) {
            int before=mock.GenerationCalls;
            var launch=FindButton(root,"Lancer");
            Validation.Require(launch!=null&&launch.IsEnabled,"Le bouton Lancer est indisponible.");
            launch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            launch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            root.UpdateLayout();
            Validation.Require(screen=="Génération"&&Application.Current.Windows.Count==1&&
                FindControl<Grid>(root,"Traitement en cours")!=null,"La génération ne démarre pas directement avec sa progression.");
            await WaitForWork();
            Validation.Require(mock.GenerationCalls==before+1&&screen=="Résultat"&&result.Entry.Style==style.name&&result.Entry.Cost==.012m,
                "La génération n’a pas renvoyé le résultat attendu.");
        }
        internal async Task VerifyScreens(string folder) {
            Validation.CheckDpi(this,folder);
            if(Local.HasKey)Validation.Require(Local.Key==Validation.FixtureKey,"Clé DPAPI non récupérée dans le nouveau processus.");
            if(File.Exists(Path.Combine(Local.Root,"settings.json")))
                Validation.Require(settings.Model=="test/images"&&settings.Variants[RoyalStyleId]=="test/chat"&&
                    settings.Prompts["astronaute"]=="Example prompt","Les réglages existants ne sont pas récupérés après redémarrage.");
            settings.Simulation=true;settings.Kiosk=false;settings.Input="";ApplyKiosk();ShowHome();
            await Capture(folder,"01-accueil");
            var fixture=styles.First(item=>item.id=="paris");
            var testImage=styles.First(item=>item.id=="enfant");
            var photo=await Task.Run(()=>Pictures.Load(Path.Combine(Local.Assets,testImage.image)));
            await Accept(photo);
            ShowCatalog();await Capture(folder,"02-catalogue");
            FindButton(root,fixture.name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var launch=FindButton(root,"Lancer");
            launch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            launch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Validation.Require(screen=="Génération","Le bouton Lancer ne déclenche pas la simulation.");
            await Capture(folder,"03-generation");
            await WaitForWork();
            Validation.Require(result!=null&&result.Entry.Cost==0&&history.Count==1,"Simulation, historique ou protection contre double activation.");
            await Capture(folder,"04-resultat");
            string outgoing=Path.Combine(folder,"Portrait d’essai.png");
            await Task.Run(()=>Pictures.Export(result.Photo,outgoing,true));
            Validation.Require(File.Exists(outgoing),"Export depuis le résultat manquant.");
            ShowOperator();await Capture(folder,"05-parametres");
            keyDraft.Password=Validation.FixtureKey;
            Validation.Require(DraftKey()==Validation.FixtureKey,"Liaison visuelle de la saisie de clé.");
            keyMask.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Validation.Require(keyVisible.Text==Validation.FixtureKey,"Bascule visible de la seule saisie.");
            keyMask.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
            Validation.Require(DraftKey()==Validation.FixtureKey&&keyVisible.Text.Length==0,"Masquage de la saisie.");
            var mock=new Validation.MockRouter(photo) {ExpectedPrompt=fixture.prompt};
            var transport=Router.Client;
            using(var client=new HttpClient(mock){BaseAddress=new Uri("https://openrouter.ai/api/v1/")}){
                Router.Client=client;
                try {
                    Local.TestEnvironmentKey="different-source";
                    var test=FindButton(root,"Tester la connexion");
                    Validation.Require(test!=null,"Bouton de test de clé invisible.");
                    test.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    for(int i=0;i<30&&busy;i++)await Task.Delay(50);
                    Validation.Require(mock.KeyCalls==1&&keyStatus.Text.Contains("Connexion réussie"),"Le bouton ne teste pas le brouillon.");
                    Local.TestEnvironmentKey="";
                    selectSection("LumaBooth");
                    selectSection("OpenRouter");
                    Validation.Require(DraftKey()==Validation.FixtureKey&&keyVisible.Text.Length==0,"Le changement de page efface ou révèle la saisie.");
                    ClearDraft();
                    selectSection("Comparateur");
                    await RunComparison(photo,fixture,new[]{
                        new Model {Id="test/images",Name="Réponse simulée A",ImagesApi=true},
                        new Model {Id="test/chat",Name="Réponse simulée B",Text=true}
                    },"approved",Validation.FixtureKey);
                    Validation.Require(mock.GenerationCalls==2&&compareCards.Children.Count==2&&history.Take(2).All(entry=>entry.Cost==.012m),
                        "Comparateur, photo ou prompt désynchronisé.");
                }finally {Router.Client=transport;}
            }
            await Capture(folder,"06-comparateur");
            selectSection("Historique");await Capture(folder,"07-historique");
            selectSection("Impression");await Capture(folder,"08-reglages-impression");
            int[,] resolutions={{1366,768},{1920,1080},{1080,1920}};
            Content=new System.Windows.Controls.Border();
            await Dispatcher.InvokeAsync(()=>UpdateLayout(),System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var parameters=new System.Windows.Interop.HwndSourceParameters("FAMY catalogue validation",2600,2600) {
                WindowStyle=unchecked((int)0x80000000),ExtendedWindowStyle=0x08000080
            };
            using(var viewport=new System.Windows.Interop.HwndSource(parameters)) {
                viewport.RootVisual=root;
                try {
                    foreach(int dpi in new[]{96,120,144,192})for(int index=0;index<3;index++) {
                        int width=resolutions[index,0],height=resolutions[index,1];
                        ShowCatalog();
                        await Capture(folder,"dpi-"+width+"x"+height+"-"+(dpi*100/96),dpi,width,height);
                    }
                } finally {
                    viewport.RootVisual=null;
                    root.ClearValue(WidthProperty);root.ClearValue(HeightProperty);Content=root;
                }
            }
            ShowHome();
            selected=fixture;
            var cancelled=StartGeneration();
            if(generationCancel!=null)generationCancel.Cancel();
            await cancelled;
            Validation.Require(history[0].State=="Annulé"&&screen=="Catalogue","Annulation du parcours.");
            await VerifyGenerationRequests(photo,folder);
            await VerifyLanguage(photo,folder);
            await VerifySessions(folder);
            EndSession();
            Validation.Require(original==null&&result==null&&resultImage==null&&originalImage==null&&compareCards==null,"Session non libérée.");
            Validation.Require(Validation.Blocker.Requests==0,"Une simulation a tenté une connexion.");
        }
        async Task VerifySessions(string folder) {
            var salt=Local.Salt();
            var hash=Local.HashPin("123456",salt);
            Validation.Require(ConstantPin("123456",salt,hash)&&!ConstantPin("123457",salt,hash)&&!ConstantPin("123456",Local.Salt(),hash),"Validation du code.");
            Validation.Require(BoothPrint.InteractiveQueue("Microsoft Print to PDF")&&!BoothPrint.InteractiveQueue("Imprimante photo"),"Impression interactive du kiosque.");
            settings.Kiosk=true;
            settings.Input=Path.Combine(folder,"session");
            Directory.CreateDirectory(settings.Input);
            EndSession();root.UpdateLayout();
            Validation.Require(FindButton(root,"Importer une photo")==null,"Explorateur accessible en kiosque.");
            await Scan();
            string partial=Path.Combine(settings.Input,"partial.jpg");
            File.WriteAllBytes(partial,new byte[]{255,216});
            var source=File.ReadAllBytes(Path.Combine(Local.Assets,styles[5].image));
            File.WriteAllBytes(Path.Combine(settings.Input,"a.jpg"),source);
            await Scan();await Task.Delay(1500);await Scan();
            Validation.Require(original!=null&&original.Name=="a.jpg","Nouvelle capture perdue.");
            File.WriteAllBytes(Path.Combine(settings.Input,"b.jpg"),File.ReadAllBytes(Path.Combine(Local.Assets,styles[6].image)));
            await Scan();await Task.Delay(1500);await Scan();
            Validation.Require(queued==1&&original.Name=="a.jpg","Capture successive mal gérée.");
            var late=Accept(original);
            EndSession();
            await late;
            Validation.Require(original==null,"Décodage tardif affiché après la fin de session.");
            File.WriteAllBytes(partial,File.ReadAllBytes(Path.Combine(Local.Assets,styles[7].image)));
            File.WriteAllBytes(Path.Combine(settings.Input,"duplicate.jpg"),source);
            await Scan();await Task.Delay(1500);await Scan();
            Latest();await WaitForWork();
            Validation.Require(original==null&&queued==0,"Capture consommée, partielle ou en attente réapparue.");
            File.WriteAllBytes(Path.Combine(settings.Input,"c.jpg"),File.ReadAllBytes(Path.Combine(Local.Assets,styles[8].image)));
            await Scan();await Task.Delay(1500);await Scan();
            Validation.Require(original!=null&&original.Name=="c.jpg","Session suivante inutilisable.");
            selected=styles[0];
            var active=StartGeneration();
            CheckIdle(3601);
            Validation.Require(busy&&original!=null&&!generationCancel.IsCancellationRequested,"Expiration pendant la génération.");
            await active;
            ShowOperator();selectSection("Comparateur");
            AddComparison(result,resultImage);
            CheckIdle(settings.IdleSeconds-5);
            Validation.Require(warned&&operatorOpen,"Avertissement absent.");
            CheckIdle(settings.IdleSeconds);
            Validation.Require(screen=="Photo"&&original==null&&result==null&&compareCards==null&&!operatorOpen&&selectSection==null,"Expiration incomplète.");
            await Scan();Latest();await WaitForWork();
            Validation.Require(original==null,"Réapparition après expiration.");
            settings.Kiosk=false;settings.Input="";
            File.AppendAllText(Path.Combine(folder,"validation.log"),"OK kiosque, captures partielles et successives, fin, doublons, expiration et comparateur"+Environment.NewLine);
        }
        async Task VerifyLanguage(Photo photo,string folder) {
            settings.Simulation=true;
            ShowHome();
            languageSelector.SelectedIndex=1;
            root.UpdateLayout();
            Validation.Require(FindButton(root,"Operator")!=null&&FindButton(root,"Import a photo")!=null,
                "The English selection did not update the home screen.");
            L.Load(Local.Root);
            Validation.Require(L.Language=="en","The selected language could not be reloaded.");
            Validation.Require(HistoryStyle(new Entry {Style="Paris la nuit"})=="Paris at Night",
                "History from an earlier version did not translate.");
            Validation.Require(styles.All(style=>!string.IsNullOrWhiteSpace(style.nameEn)&&!string.IsNullOrWhiteSpace(style.summaryEn)),
                "A style translation is missing.");

            var latest=FindButton(root,"Latest LumaBooth photo");
            latest.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForWork();
            Validation.Require(notice.Text=="Select the LumaBooth originals folder.","The capture error did not translate.");
            ShowCatalog();
            root.UpdateLayout();
            FindButton(root,"Paris at Night").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await StartGeneration();
            root.UpdateLayout();
            Validation.Require(screen=="Résultat","The English simulation failed: "+notice.Text);
            Validation.Require(FindButton(root,"End session")!=null,"The English result screen is missing End session.");
            await Capture(folder,"10-result-en");

            ShowOperator();
            root.UpdateLayout();
            Validation.Require(FindControl<CheckBox>(root,"Require ZDR routing")!=null,"Missing English privacy option.");
            var mock=new Validation.MockRouter(photo) {Status=401};
            var transport=Router.Client;
            using(var client=new HttpClient(mock){BaseAddress=new Uri("https://openrouter.ai/api/v1/")}) {
                Router.Client=client;
                try {
                    keyDraft.Password=Validation.FixtureKey;
                    FindButton(root,"Test connection").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await WaitForWork();
                    Validation.Require(keyStatus.Text.Contains("Invalid key")&&notice.Text.Contains("has been revoked"),
                        "The OpenRouter error did not translate.");
                } finally {Router.Client=transport;ClearDraft();}
            }
            await Capture(folder,"11-operator-en");
            ShowHome();
            languageSelector.SelectedIndex=0;
            root.UpdateLayout();
            L.Load(Local.Root);
            Validation.Require(L.Language=="fr"&&FindButton(root,"Importer une photo")!=null,"Switching back to French failed.");
            File.AppendAllText(Path.Combine(folder,"validation.log"),"OK bascule FR/EN, persistance, simulation, catalogue, historique et erreurs traduites"+Environment.NewLine);
        }
    }
}
