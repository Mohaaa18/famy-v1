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
                    string status=BoothPrint.Print(photo,printer,paper,2,pdf);
                    for(int i=0;i<60&&!File.Exists(pdf);i++)Thread.Sleep(250);
                    Require(File.Exists(pdf)&&new FileInfo(pdf).Length>1000,"Sortie virtuelle manquante pour "+paper);
                    Require(System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(pdf),0,4)=="%PDF","Sortie non PDF.");
                    Log(folder,"OK sortie Microsoft Print to PDF "+paper+", deux pages demandées · "+status);
                }
                return 0;
            }catch(Exception error){Log(folder,"ÉCHEC impression virtuelle "+error);return 1;}
        }
        public static int Core(string folder) {
            Directory.CreateDirectory(folder);
            try{
                Local.Root=Path.Combine(folder,"Data");
                Directory.CreateDirectory(Local.Photos);
                VerifySettings();
                Log(folder,"OK persistance des paramètres");
                var styles=Local.Json.Deserialize<List<Style>>(File.ReadAllText(Path.Combine(Local.Assets,"modes.json")));
                var photo=VerifyPictures(folder,styles);
                Log(folder,"OK "+styles.Count+" visuels et prompts, JPEG/PNG, paysage/portrait, EXIF, haute résolution, fichier volumineux et corrompu, exports atomiques");
                VerifyInbox(folder,styles);
                Log(folder,"OK surveillance, reprise après arrêt, captures successives, groupe partiel, doublons, changement de dossier, dossier inaccessible");
                VerifyRouter(photo,styles).GetAwaiter().GetResult();
                Log(folder,"OK requêtes OpenRouter simulées pour "+styles.Count+" styles, résolution des modèles, erreurs HTTP et réseau, délai, annulation et coûts");
                return 0;
            } catch(Exception error){Log(folder,"ÉCHEC "+error);return 1;}
        }
        static void VerifySettings() {
            var settings=new Settings {Input="C:\\Événement test\\Originaux",Printer="Microsoft Print to PDF",Simulation=false,Retention=4,Model="test/images"};
            settings.Prompts.Add("astronaute","Example prompt");
            settings.Variants.Add("prince","test/chat");
            Local.Write("settings.json",settings);
            var restored=Local.Read("settings.json",new Settings());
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
            Local.StoreKey(FixtureKey,false);
            Log(Path.GetDirectoryName(Local.Root),"OK DPAPI, vide sans écrasement, remplacement et suppression explicite");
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
            var photo=Pictures.Load(jpeg);
            string originalHash=Local.Hash(File.ReadAllBytes(jpeg));
            string jpg=Path.Combine(input,"export.jpg"),png=Path.Combine(input,"export.png");
            Pictures.Export(photo,jpg,false);Pictures.Export(photo,png,true);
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
            return photo;
        }
        static void VerifyInbox(string folder,List<Style> styles) {
            string dir=Path.Combine(folder,"LumaBooth fermé"),next=Path.Combine(folder,"Nouvel événement");
            Directory.CreateDirectory(dir);Directory.CreateDirectory(next);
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
                        Require(output.Bytes.Length>1000&&entry.Cost==.012m,"Coût ou réponse image incorrecte.");
                    }
                    Require(handler.GenerationCalls==styles.Count,"Un autre appel de génération a été émis.");
                    handler.ExpectedZdr=false;
                    foreach(var model in models)
                        await Router.Edit(photo,handler.ExpectedPrompt,FixtureKey,"approved",model,new Entry(),requireZdr:false).ConfigureAwait(false);
                    Require(handler.GenerationCalls==styles.Count+models.Count,"Le routage adulte n’a pas été vérifié sur les deux API.");
                    handler.ExpectedZdr=true;
                    Require((await Router.CheckKey(FixtureKey).ConfigureAwait(false)).Contains("valide"),"Test de connexion simulé.");
                    foreach(var code in new[]{400,401,402,403,404,429,500,502,503}) {
                        handler.Status=code;
                        try{await Router.CheckKey(FixtureKey).ConfigureAwait(false);throw new InvalidOperationException("Statut HTTP ignoré.");}
                        catch(RouterError error){Require(error.Status==code,"Statut HTTP perdu.");}
                    }
                    handler.Status=0;
                    handler.ErrorMode="offline";
                    try{await Router.CheckKey(FixtureKey).ConfigureAwait(false);throw new InvalidOperationException("Réseau indisponible ignoré.");}
                    catch(RouterError error){Require(error.Message.Contains("connexion"),"Erreur réseau inexploitable.");}
                    handler.ErrorMode="timeout";
                    try{await Router.CheckKey(FixtureKey).ConfigureAwait(false);throw new InvalidOperationException("Délai ignoré.");}
                    catch(RouterError error){Require(error.Message.Contains("Délai"),"Erreur de délai inexploitable.");}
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
            public int Status,GenerationCalls,KeyCalls;
            public bool ExpectedZdr=true;
            public MockRouter(Photo photo){image=Convert.ToBase64String(photo.Bytes);}
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancel) {
                Require(request.RequestUri.Scheme=="https"&&request.Headers.Authorization.Scheme=="Bearer"&&request.Headers.Authorization.Parameter==FixtureKey,"Transport ou authentification incorrecte.");
                if(Status!=0)return new HttpResponseMessage((HttpStatusCode)Status){Content=new StringContent("{\"error\":{\"code\":"+Status+"}}")};
                if(ErrorMode=="offline")throw new HttpRequestException();
                if(ErrorMode=="timeout")throw new TaskCanceledException();
                if(ErrorMode=="slow")await Task.Delay(15000,cancel).ConfigureAwait(false);
                string path=request.RequestUri.AbsolutePath,json;
                if(path.EndsWith("/images/models"))json="{\"data\":[{\"id\":\"test/images\",\"name\":\"Image\",\"supported_parameters\":{\"input_references\":{\"max\":1}}},{\"id\":\"test/no-reference\"}]}";
                else if(path.EndsWith("/models"))json="{\"data\":[{\"id\":\"test/chat\",\"name\":\"Chat\",\"architecture\":{\"input_modalities\":[\"image\"],\"output_modalities\":[\"image\",\"text\"]}},{\"id\":\"test/vision\",\"architecture\":{\"input_modalities\":[\"image\"],\"output_modalities\":[\"text\"]}}]}";
                else if(path.EndsWith("/key")){Interlocked.Increment(ref KeyCalls);json="{\"data\":{\"limit_remaining\":12}}";}
                else if(path.EndsWith("/generation"))json="{\"data\":{\"total_cost\":0.012}}";
                else {
                    Interlocked.Increment(ref GenerationCalls);
                    string incoming=await request.Content.ReadAsStringAsync().ConfigureAwait(false);
                    Require(incoming.Contains(Local.Json.Serialize(ExpectedPrompt))&&incoming.Contains(image),"Le prompt ou le portrait ne correspond pas au mode.");
                    Require(incoming.Contains("\"zdr\":"+(ExpectedZdr?"true":"false"))&&incoming.Contains("\"only\":["+Local.Json.Serialize(ExpectedProvider)+"]")&&
                        incoming.Contains("\"allow_fallbacks\":false")&&incoming.Contains("\"data_collection\":\"deny\""),"Routage invalide.");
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
                catch(Exception error){Log(folder,"ÉCHEC WPF "+error);code=1;}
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
            settings.Simulation=false;settings.AdultProvider="approved";settings.MinorProvider="";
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
                    Validation.Require(!launch.IsEnabled&&consent.SelectedIndex==0,"Une autorisation a été présumée.");
                    consent.SelectedIndex=2;
                    Validation.Require(!accept.IsEnabled&&!launch.IsEnabled,"Envoi autorisé à un fournisseur mineurs non renseigné.");
                    launch.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Validation.Require(mock.GenerationCalls==0&&screen=="Catalogue","Envoi tenté sans fournisseur ni autorisation.");
                    consent.SelectedIndex=1;accept.IsChecked=true;
                    mock.ExpectedZdr=false;
                    foreach(var id in new[]{"footballeur","enseignant","cuisiniere"}) {
                        ShowCatalog();root.UpdateLayout();
                        var style=styles.Single(item=>item.id==id);
                        FindButton(root,style.name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                        mock.ExpectedPrompt=style.prompt;
                        await VerifyLaunch(mock,style);
                    }

                    generationAuthorized=false;
                    settings.MinorProvider="approved-minors";
                    ShowCatalog();root.UpdateLayout();
                    var royal=styles.Single(item=>item.id==RoyalStyleId);
                    FindButton(root,royal.name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    root.UpdateLayout();
                    consent=FindControl<ComboBox>(root,"Autorisation pour cette photo");
                    accept=FindControl<CheckBox>(root,"Autoriser l’envoi et les frais");
                    consent.SelectedIndex=2;accept.IsChecked=true;
                    mock.ExpectedProvider="approved-minors";mock.ExpectedZdr=true;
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

                    ShowOperator();selectSection("Comparateur");root.UpdateLayout();
                    foreach(var option in comparisonSelection)option.Item2.IsChecked=true;
                    mock.ExpectedPrompt=styles[0].prompt;
                    int before=mock.GenerationCalls;
                    var compare=FindButton(root,"Lancer la comparaison");
                    compare.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Validation.Require(busy&&Application.Current.Windows.Count==1,"La comparaison n’a pas démarré directement.");
                    await WaitForWork();
                    Validation.Require(mock.GenerationCalls==before+2&&compareCards.Children.Count==2,"Requêtes de comparaison incorrectes.");

                    await Accept(photo);
                    Validation.Require(royalRole==RoyalRole.Automatic&&generationAudience==Audience.Unspecified&&!generationAuthorized,
                        "Les choix de la photo précédente ont été réutilisés.");
                } finally {Router.Client=transport;}
            }
            File.AppendAllText(Path.Combine(folder,"validation.log"),"OK clic WPF direct et progression, trois nouveaux styles, trois rôles royaux, comparaison, rejet sans autorisation et fournisseur/ZDR selon le public"+Environment.NewLine);
        }
        async Task VerifyLaunch(Validation.MockRouter mock,Style style) {
            int before=mock.GenerationCalls;
            var launch=FindButton(root,"Lancer");
            Validation.Require(launch!=null&&launch.IsEnabled,"Le bouton Lancer est indisponible après autorisation.");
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
            var printers=BoothPrint.Printers();
            File.AppendAllText(Path.Combine(folder,"validation.log"),"Files Windows détectées : "+string.Join(" | ",printers)+Environment.NewLine);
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
                    var test=FindButton(root,"Tester la connexion");
                    Validation.Require(test!=null,"Bouton de test de clé invisible.");
                    test.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Button.ClickEvent));
                    for(int i=0;i<30&&busy;i++)await Task.Delay(50);
                    Validation.Require(mock.KeyCalls==1&&keyStatus.Text.Contains("Connexion réussie"),"Le bouton ne teste pas le brouillon.");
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
            EndSession();
            Validation.Require(original==null,"Session non libérée.");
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
