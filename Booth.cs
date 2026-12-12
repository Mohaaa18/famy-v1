using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Famy {
    static class Program {
        [STAThread]
        static int Main(string[] args) {
            Local.IsTest=args.Length==2&&(args[0]=="--core-test"||args[0]=="--virtual-print-test"||args[0]=="--verify");
            if(!Local.IsTest)L.Load(Local.Root);
            else {
                if(!Validation.Prepare(args[0],args[1]))return 2;
                Router.Client=new System.Net.Http.HttpClient(Validation.Blocker){BaseAddress=new Uri("https://openrouter.ai/api/v1/")};
            }
            if(args.Length==2&&(args[0]=="--openrouter-probe"||args[0]=="--openrouter-probe-anonymous"))
                return OpenRouterProbe(args[1],args[0].EndsWith("-anonymous",StringComparison.Ordinal));
            if(args.Length==2&&args[0]=="--core-test")return Validation.Core(args[1]);
            if(args.Length==2&&args[0]=="--virtual-print-test")return Validation.VirtualPrint(args[1]);
            var application=new Application {ShutdownMode=ShutdownMode.OnMainWindowClose};
            try {
                using(var stream=typeof(Program).Assembly.GetManifestResourceStream("Famy.Theme"))
                    application.Resources=(ResourceDictionary)System.Windows.Markup.XamlReader.Load(stream);
                if(args.Length==2&&args[0]=="--verify")return Validation.Desktop(application,args[1]);
                bool first;
                using(var mutex=new Mutex(true,"Local\\FAMY.AI.Booth",out first)) {
                    if(!first)return 0;
                    Directory.CreateDirectory(Local.Root);
                    Local.CheckFolder(Local.Root);
                    using(var lease=new FileStream(Path.Combine(Local.Root,"booth.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None))
                        return application.Run(new Booth());
                }
            } catch(Exception error) {
                if(args.Length==2&&(args[0]=="--verify"||args[0]=="--core-test")){
                    Directory.CreateDirectory(args[1]);File.WriteAllText(Path.Combine(args[1],"startup-error.log"),error.GetType().Name);return 1;
                }
                MessageBox.Show(L.Message(error,"FAMY AI n’a pas pu démarrer. Vérifiez le dossier de données et les droits du compte Windows."),"FAMY AI");
                return 1;
            }
        }
        static int OpenRouterProbe(string output,bool anonymous) {
            string text;
            int code=0;
            try {
                Router.Initialize();
                Router.CheckKey(anonymous?null:Local.Key).GetAwaiter().GetResult();
                text=L.Get("HTTP 200 · réponse de GET /api/v1/key validée.");
            } catch(RouterError error) {text=error.Message;code=2;}
            catch(IOException error) {text=L.Message(error,"Clé enregistrée inaccessible");code=3;}
            catch(UnauthorizedAccessException) {text=L.Get("Windows 0x80070005 · accès au fichier de clé refusé.");code=3;}
            catch(FormatException) {text=L.Get("Format de clé API invalide.");code=3;}
            catch(Exception error) {text=L.Get("Erreur Windows 0x")+error.HResult.ToString("X8")+" · "+error.GetType().Name;code=4;}
            try {
                using(var stream=new FileStream(output,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using(var writer=new StreamWriter(stream))writer.WriteLine(text);
            } catch(IOException) {return 4;}
            catch(UnauthorizedAccessException) {return 4;}
            return code;
        }
    }

    sealed partial class Booth : Window {
        const string RoyalStyleId="prince";
        const string OperationFailed="L’opération a échoué. Vérifiez le fichier, les réglages ou l’imprimante et réessayez.";
        enum RoyalRole { Automatic, Prince, Princess }

        Settings settings;
        readonly List<Style> styles;
        List<Entry> history;
        List<Model> models=new List<Model>();
        Photo original;
        BitmapSource originalImage,resultImage;
        Generation result;
        Style selected;
        RoyalRole royalRole;
        DateTime since=DateTime.UtcNow;
        readonly Stopwatch idle=Stopwatch.StartNew();
        bool warned,closed,browsing;
        bool Pick(Microsoft.Win32.FileDialog picker) {
            DateTime stamp=since;
            browsing=true;
            try {return picker.ShowDialog(this)==true&&stamp==since&&!closed;}
            catch(Exception){Notify(L.Get("Impossible d’ouvrir le sélecteur Windows. Vérifiez le dossier."),true);return false;}
            finally {browsing=false;}
        }
        readonly SemaphoreSlim historyGate=new SemaphoreSlim(1);
        readonly Dictionary<Entry,TextBlock> costs=new Dictionary<Entry,TextBlock>();
        readonly Func<string> readGenerationKey;
        Action<Photo> retainPhoto=Local.Keep;
        readonly Grid root=new Grid();
        readonly ContentControl host=new ContentControl {HorizontalContentAlignment=HorizontalAlignment.Stretch,VerticalContentAlignment=VerticalAlignment.Stretch};
        readonly TextBlock notice=Ui.Text(""),route=Ui.Text("",13,true,"Muted");
        readonly Button openOperator,minimize,maximize,closeWindow;
        readonly StackPanel windowTools;
        readonly DispatcherTimer monitor=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(850)};
        readonly CaptureInbox inbox;
        readonly Dictionary<string,BitmapSource> demos=new Dictionary<string,BitmapSource>();
        string screen="Photo",category="Tous",apiState="",watchState="",noticeText="";
        bool watching,busy,operatorOpen;
        int failures,queued;
        DateTime retry=DateTime.MinValue,lastCleanup=DateTime.MinValue;
        CancellationTokenSource generationCancel;
        Action refreshHome;
        public Booth(bool verification=false,Func<string> readGenerationKey=null) {
            this.readGenerationKey=readGenerationKey??(()=>Local.Key);
            settings=Local.LoadSettings();
            history=Local.Read("history.json",new List<Entry>(),items=>items.All(e=>e!=null&&
                e.State!=null&&e.Style!=null&&e.Model!=null&&e.Date!=null)).Take(300).ToList();
            inbox=new CaptureInbox();
            noticeText=Local.Warning;
            styles=Local.Catalogue();
            Title="FAMY AI";Width=1280;Height=830;MinWidth=460;MinHeight=330;WindowStyle=WindowStyle.None;
            WindowStartupLocation=WindowStartupLocation.CenterScreen;Background=Ui.Tone("Background");Foreground=Ui.Tone("Text");
            FontFamily=(FontFamily)Application.Current.Resources["UiFont"];FontSize=14;UseLayoutRounding=true;SnapsToDevicePixels=true;
            TextOptions.SetTextFormattingMode(this,TextFormattingMode.Ideal);
            Ui.Chrome(this);
            root.Background=Ui.Tone("Background");
            root.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
            var brand=Ui.Text("FAMY",23,true);
            var ai=Ui.Text("AI",12,true);ai.Margin=new Thickness(9,0,0,0);ai.VerticalAlignment=VerticalAlignment.Center;
            var logo=new StackPanel {Orientation=Orientation.Horizontal};
            logo.Children.Add(brand);logo.Children.Add(ai);
            openOperator=Ui.Button("",OpenOperator,"shield");openOperator.MinHeight=36;
            minimize=Ui.Symbol("","min",()=>WindowState=WindowState.Minimized);
            maximize=Ui.Symbol("","max",()=>WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized);
            closeWindow=Ui.Symbol("","close",Close);
            windowTools=new StackPanel {Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
            foreach(var button in new[]{openOperator,minimize,maximize,closeWindow}) {
                button.Margin=new Thickness(5,0,0,0);windowTools.Children.Add(button);
            }
            RefreshWindowLanguage();
            var bar=new Grid {Margin=new Thickness(23,9,13,9)};
            bar.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
            bar.ColumnDefinitions.Add(new ColumnDefinition());
            bar.ColumnDefinitions.Add(new ColumnDefinition {Width=GridLength.Auto});
            bar.Children.Add(logo);route.VerticalAlignment=VerticalAlignment.Center;route.HorizontalAlignment=HorizontalAlignment.Center;
            Grid.SetColumn(route,1);bar.Children.Add(route);Grid.SetColumn(windowTools,2);bar.Children.Add(windowTools);
            var header=new Border {Child=bar,Background=Ui.Tone("Surface"),BorderBrush=Ui.Tone("Border"),BorderThickness=new Thickness(0,0,0,1)};
            header.MouseLeftButtonDown+=(s,e)=>{
                if(settings.Kiosk||e.Handled||e.LeftButton!=MouseButtonState.Pressed)return;
                if(e.ClickCount==2){WindowState=WindowState==WindowState.Maximized?WindowState.Normal:WindowState.Maximized;return;}
                try {DragMove();}catch(InvalidOperationException){}
            };
            root.Children.Add(header);Grid.SetRow(host,1);root.Children.Add(host);
            notice.Margin=new Thickness(22,9,22,10);notice.Foreground=Ui.Tone("Muted");
            var footer=new Border {Child=notice,Background=Ui.Tone("Surface"),BorderBrush=Ui.Tone("Border"),BorderThickness=new Thickness(0,1,0,0)};
            Grid.SetRow(footer,2);root.Children.Add(footer);Content=root;
            SizeChanged+=(s,e)=>route.Visibility=ActualWidth>=780?Visibility.Visible:Visibility.Collapsed;
            Closing+=CloseRequested;
            Closed+=(s,e)=>{closed=true;monitor.Stop();};
            WatchActivity(this);
            monitor.Tick+=async(s,e)=>{CheckIdle(idle.Elapsed.TotalSeconds);await Scan();};
            Router.Initialize();
            if(!verification)monitor.Start();
            ApplyKiosk();
            SetKeyStatus();
            ShowHome();
            if(noticeText.Length>0)Notify(noticeText,true);
        }
        internal void WatchActivity(Window window) {
            window.PreviewKeyDown+=(s,e)=>Activity();
            window.PreviewMouseDown+=(s,e)=>Activity();
            window.PreviewMouseWheel+=(s,e)=>Activity();
            window.PreviewTouchDown+=(s,e)=>Activity();
            window.PreviewMouseMove+=(s,e)=>{if(e.LeftButton==MouseButtonState.Pressed)Activity();};
        }
        void Activity() {
            idle.Restart();
            if(warned){warned=false;Notify("");}
        }
        void CheckIdle(double seconds) {
            if(!settings.Kiosk||busy||(original==null&&!operatorOpen&&OwnedWindows.Count==0))return;
            int left=settings.IdleSeconds-(int)seconds;
            if(left<=0) {
                foreach(Window dialog in OwnedWindows.Cast<Window>().ToArray())dialog.Close();
                EndSession();
            } else if(left<=15) {
                warned=true;
                Notify(L.Format("Fin de session dans {0} s. Touchez l’écran pour continuer.",left));
            }
        }
        void ResetBoundary() {
            since=DateTime.UtcNow;
            queued=0;
            Activity();
        }
        void SetKeyStatus() {
            apiState=Local.HasEnvironmentKey?"Clé fournie par l’environnement":Local.HasSavedKey?"Clé enregistrée":"Clé non configurée";
        }
        void ApplyKiosk() {
            minimize.Visibility=settings.Kiosk?Visibility.Collapsed:Visibility.Visible;
            maximize.Visibility=minimize.Visibility;
            closeWindow.Visibility=minimize.Visibility;
            ResizeMode=settings.Kiosk?ResizeMode.NoResize:ResizeMode.CanResize;
            if(settings.Kiosk)WindowState=WindowState.Maximized;
        }
        void CloseRequested(object sender,CancelEventArgs args) {
            if(busy) {
                args.Cancel=true;
                CancelRequest();
                return;
            }
            if(settings.Kiosk&&!operatorOpen) {args.Cancel=true;Notify(L.Get("Ouvrez les paramètres opérateur pour fermer FAMY AI."),true);}
        }
        void CancelRequest() {
            var active=generationCancel;
            if(active!=null&&!active.IsCancellationRequested&&(settings.Simulation||
                Ui.Confirm(this,L.Get("Annuler la demande ?"),L.Get("Une demande déjà reçue par OpenRouter peut être facturée."),L.Get("Annuler la demande"))))
                if(active==generationCancel)active.Cancel();
        }
        void Notify(string message,bool error=false) {
            noticeText=message;notice.Text=message;notice.Foreground=error?Ui.Color("#FFD0C3"):Ui.Tone("Muted");
            System.Windows.Automation.AutomationProperties.SetName(notice,message);
        }
        async Task Work(string label,Func<Task> action,bool useHostLock=true) {
            if(busy||closed)return;
            Activity();busy=true;openOperator.IsEnabled=false;
            if(useHostLock)host.IsEnabled=false;
            Notify(label);
            try {await action();}
            catch(OperationCanceledException) {
                Notify(L.Get(settings.Simulation?"Annulé":"Demande annulée. Si elle a été envoyée, vérifiez l’activité OpenRouter avant de relancer."));
            }
            catch(InvalidDataException error) {Notify(L.Message(error,OperationFailed),true);}
            catch(IOException error) {
                string message=L.Message(error,OperationFailed);
                if(settings.Kiosk&&!operatorOpen&&(error is RouterError||message.StartsWith("DPAPI")||message.StartsWith("HTTP")||
                    message.Contains("HRESULT")||message.Contains("Winsock")||message.Contains("TIMEOUT")))
                    message=L.Get("Service indisponible. Contactez l’opérateur avant de réessayer.");
                Notify(message,true);
            }
            catch(UnauthorizedAccessException) {Notify(L.Get("Accès refusé par Windows. Vérifiez les permissions du fichier ou du dossier."),true);}
            catch(Exception) {Notify(L.Get(OperationFailed),true);}
            finally {busy=false;openOperator.IsEnabled=true;host.IsEnabled=true;Activity();}
        }
        DockPanel Page(string name,string title,string subtitle,params FrameworkElement[] actions) {
            if(operatorOpen&&name!="Paramètres"){
                ReleaseOperator();
                Notify("");
                if(original==null&&settings.Kiosk)ResetBoundary();
            }
            costs.Clear();
            screen=name;operatorOpen=name=="Paramètres";refreshHome=null;route.Text=L.Get(name);
            var page=new DockPanel {Margin=new Thickness(26,19,26,13),LastChildFill=true};
            var heading=new DockPanel {Margin=new Thickness(0,0,0,15)};
            if(actions.Length>0) {
                var menu=Ui.Row(actions);menu.VerticalAlignment=VerticalAlignment.Center;
                DockPanel.SetDock(menu,Dock.Right);heading.Children.Add(menu);
            }
            var titleText=Ui.Text(title,32,true);
            var subtitleText=Ui.Text(subtitle,14,false,"Muted");
            var text=Ui.Stack(titleText,subtitleText);
            heading.Children.Add(text);DockPanel.SetDock(heading,Dock.Top);page.Children.Add(heading);
            page.SizeChanged+=(s,e)=>{
                bool compact=host.ActualHeight<530;
                page.Margin=compact?new Thickness(17,8,17,7):new Thickness(26,19,26,13);
                heading.Margin=compact?new Thickness(0,0,0,4):new Thickness(0,0,0,15);
                titleText.FontSize=compact?23:32;titleText.LineHeight=compact?30:44;
                subtitleText.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
            };
            host.Content=page;return page;
        }
        static FrameworkElement Split(FrameworkElement stage,FrameworkElement commands) {
            var grid=new Grid {VerticalAlignment=VerticalAlignment.Top};
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(278)});
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition {Height=GridLength.Auto});
            grid.Children.Add(stage);grid.Children.Add(commands);
            var scroll=Ui.Scroll(grid);
            Action align=()=>{
                bool wide=scroll.ActualWidth>=790;
                grid.Height=wide?Math.Max(420,scroll.ViewportHeight):double.NaN;
                grid.RowDefinitions[0].Height=wide?new GridLength(1,GridUnitType.Star):new GridLength(Math.Max(175,Math.Min(420,scroll.ActualWidth*.56)));
                grid.ColumnDefinitions[1].Width=wide?new GridLength(278):new GridLength(0);
                Grid.SetColumn(commands,wide?1:0);Grid.SetRow(commands,wide?0:1);
                commands.Margin=wide?new Thickness(17,0,0,0):new Thickness(0,12,0,0);
            };
            scroll.SizeChanged+=(s,e)=>align();
            scroll.ScrollChanged+=(s,e)=>{if(e.ViewportHeightChange!=0)align();};
            align();return scroll;
        }
        Border PhotoStage(BitmapSource image) {
            if(image!=null) {
                var stage=Ui.Card(Ui.Image(image),8);stage.Background=Ui.Tone("Background");return stage;
            }
            var glyph=Ui.Icon("camera",42);glyph.HorizontalAlignment=HorizontalAlignment.Center;
            var title=Ui.Text(L.Get("Aucune photo chargée"),21,true);title.TextAlignment=TextAlignment.Center;
            var body=Ui.Text(L.Get(settings.Kiosk?"Prenez une nouvelle photo avec LumaBooth.":"Importez un JPG, JPEG ou PNG, ou récupérez une capture LumaBooth."),14,false,"Muted");body.TextAlignment=TextAlignment.Center;
            var blank=Ui.Stack(glyph,title,body);blank.VerticalAlignment=VerticalAlignment.Center;blank.HorizontalAlignment=HorizontalAlignment.Center;
            return Ui.Card(blank);
        }
        void RefreshWindowLanguage() {
            Language=System.Windows.Markup.XmlLanguage.GetLanguage(L.Culture.IetfLanguageTag);
            var labels=new[]{"Opérateur","Réduire","Agrandir ou restaurer","Fermer FAMY AI"};
            for(int i=0;i<windowTools.Children.Count;i++) {
                var button=(Button)windowTools.Children[i];
                string text=L.Get(labels[i]);
                System.Windows.Automation.AutomationProperties.SetName(button,text);
                if(i==0)((TextBlock)((DockPanel)button.Content).Children[1]).Text=text;
                else button.ToolTip=text;
            }
        }
        void ChangeLanguage(ComboBox selector) {
            if(selector.SelectedIndex<0)return;
            bool wasEnglish=L.Language=="en";
            string language=selector.SelectedIndex==1?"en":"fr";
            if((language=="en")==wasEnglish)return;
            try {L.Save(Local.Root,language);}
            catch(Exception error) {
                if(!(error is IOException||error is UnauthorizedAccessException))throw;
                selector.SelectedIndex=wasEnglish?1:0;
                Notify(L.Get("Impossible d’enregistrer la langue choisie."),true);
                return;
            }
            RefreshWindowLanguage();
            Notify("");
            ShowHome();
            languageSelector.Focus();
        }
        ComboBox languageSelector;
        void ShowHome() {
            languageSelector=Ui.Select(new[]{"Français","English"},L.Language=="en"?"English":"Français");
            languageSelector.SelectionChanged+=(s,e)=>ChangeLanguage((ComboBox)s);
            var languageField=Ui.Field(L.Get("Langue / Language"),languageSelector);
            var shown=Page("Photo",L.Get("Photo originale"),L.Get("Choisissez la photo qui servira à votre transformation."),languageField);
            var actions=new List<FrameworkElement>();
            if(original!=null) {
                if(!settings.Kiosk)actions.Add(Ui.Text(original.Name,15,true));
                if(result!=null)actions.Add(Ui.Button(L.Get("Résultat"),ShowResult,"back"));
                actions.Add(Ui.Button(L.Get("Choisir un style"),()=>{category="Tous";ShowCatalog();},"next",true,true));
            }
            if(!settings.Kiosk)actions.Add(Ui.Button(L.Get("Importer une photo"),Import,"folder",original==null,true));
            var latestText=Ui.Text(L.Get("Dernière photo LumaBooth"),14,true);
            var latest=Ui.Button("",Latest,"camera",false,true);
            ((DockPanel)latest.Content).Children.RemoveAt(1);((DockPanel)latest.Content).Children.Add(latestText);
            System.Windows.Automation.AutomationProperties.SetName(latest,L.Get("Dernière photo LumaBooth"));
            if(!settings.Kiosk||original==null)actions.Add(latest);
            if(original!=null)actions.Add(Ui.Row(Ui.Button(L.Get("Imprimer"),()=>Print(original),"print"),Ui.Button(L.Get("Enregistrer"),()=>Export(original),"save"),Ui.Button(L.Get("Terminer"),EndSession)));
            var apiBadge=Ui.Text("",12,true);
            var watchBadge=Ui.Text("",12,true,"Muted");
            var information=Ui.Stack(apiBadge,watchBadge);
            actions.Add(information);
            var side=Ui.Card(Ui.Stack(actions.ToArray()),14);
            side.VerticalAlignment=VerticalAlignment.Top;
            shown.Children.Add(Split(PhotoStage(originalImage),side));
            refreshHome=()=>{
                latestText.Text=queued>0?L.Format("Ouvrir une capture ({0})",queued):L.Get("Photo LumaBooth");
                apiBadge.Text=settings.Simulation?L.Get("Simulation locale · 0 USD"):settings.Kiosk?"OpenRouter":"OpenRouter · "+L.Get(apiState);
                apiBadge.Foreground=settings.Simulation?Ui.Tone("Focus"):Ui.Tone("Muted");
                watchBadge.Text=settings.Input.Length==0?L.Get("LumaBooth · dossier non configuré"):"LumaBooth · "+L.Get(watchState.Length==0?"surveillance active":watchState);
            };
            refreshHome();
        }
        async Task Accept(Photo photo) {
            DateTime stamp=since;
            var bitmap=await Task.Run(()=>Ui.Decode(photo.Bytes));
            if(closed||stamp!=since)return;
            Activity();
            original=photo;originalImage=bitmap;result=null;resultImage=null;selected=null;category="Tous";
            ResetPhotoOptions();
            ShowHome();
            Notify(L.Get("Photo chargée. Sélectionnez un style."));
        }
        void EndSession() {
            if(busy)return;
            ResetBoundary();
            Keyboard.ClearFocus();
            category="Tous";
            original=null;originalImage=null;result=null;resultImage=null;selected=null;
            ResetPhotoOptions();ShowHome();Notify(L.Get("Session terminée."));
        }
        void ResetPhotoOptions() {
            royalRole=RoyalRole.Automatic;
        }
        async void Import() {
            if(busy||settings.Kiosk&&!operatorOpen)return;
            var picker=new Microsoft.Win32.OpenFileDialog {Filter=L.Get("Photos JPEG et PNG|*.jpg;*.jpeg;*.png"),CheckFileExists=true,Title=L.Get("Importer une photo")};
            if(!Pick(picker))return;
            await Work(L.Get("Lecture de la photo…"),async()=>await Accept(await Task.Run(()=>Pictures.Load(picker.FileName))));
        }
        async void Latest() {
            if(busy||settings.Kiosk&&original!=null)return;
            string folder=settings.Input;
            DateTime stamp=since;
            bool recovery=!settings.Kiosk;
            await Work(L.Get("Recherche de la dernière capture…"),async()=>{
                var taken=await Task.Run(()=>Tuple.Create(inbox.Take(folder,true,stamp,recovery),inbox.Count));
                var photo=taken.Item1;queued=taken.Item2;
                if(photo==null)throw L.Known(new IOException(L.Get("Aucune capture complète et lisible dans ce dossier.")));
                await Accept(photo);
            });
        }
        async Task Scan() {
            if(watching||busy||closed||browsing||OwnedWindows.Count!=0)return;
            DateTime stamp=since;
            watching=true;
            string folder=settings.Input;
            try {
                if((DateTime.UtcNow-lastCleanup).TotalHours>=1) {
                    lastCleanup=DateTime.UtcNow;int retention=settings.Retention;
                    try{await Task.Run(()=>Local.Purge(retention,false));}
                    catch(IOException){Notify(L.Get("Certaines copies locales n’ont pas pu être purgées."),true);}
                }
                if(folder.Length==0||stamp!=since||closed)return;
                int count=await Task.Run(()=>{inbox.Scan(folder,stamp);return inbox.Count;});
                if(folder!=settings.Input||stamp!=since||closed)return;
                watchState=inbox.WriteFailed?"File en mémoire uniquement. Vérifiez les droits et l’espace disque.":"surveillance active";
                queued=count;
                if(queued>0&&original==null&&!operatorOpen&&!busy&&!browsing&&OwnedWindows.Count==0){
                    await Work(L.Get("Chargement de la capture LumaBooth…"),async()=>{
                        var photo=await Task.Run(()=>inbox.Take(folder,false,stamp));
                        queued=inbox.Count;
                        if(photo!=null&&stamp==since&&!operatorOpen&&!closed)await Accept(photo);
                    });
                }
            } catch(IOException) {watchState="dossier inaccessible";}
            catch(UnauthorizedAccessException) {watchState="accès au dossier refusé";}
            catch(Exception) {watchState="dossier inaccessible";}
            finally {watching=false;if(refreshHome!=null)refreshHome();}
        }
        static Brush CategoryColor(string name) {
            return Ui.Color(name=="Enfants"?"#83D6AF":name=="Famille"?"#F1AF87":name=="Soirée"?"#D4A8F5":"#8BB9FD");
        }
        void ShowCatalog() {
            var page=Page("Catalogue",L.Get("Choisir un style"),L.Get("Sélectionnez une transformation pour ce portrait."),Ui.Button(L.Get("Photo originale"),ShowHome,"back"));
            var filters=new List<Button>();
            foreach(var name in new[]{"Tous","Enfants","Famille","Soirée","Styles"}){
                string item=name;
                filters.Add(Ui.Button(L.Get(name),()=>{category=item;ShowCatalog();},null,item==category));
            }
            var chips=Ui.Row(filters.ToArray());DockPanel.SetDock(chips,Dock.Top);page.Children.Add(chips);
            var summary=Ui.Text(selected==null?L.Get("Aucun style sélectionné"):selected.DisplayName,15,true);
            var generate=Ui.Button(L.Get("Lancer"),async()=>await StartGeneration(),"next",true);
            var royal=Ui.Select(new[]{L.Get("Automatique"),L.Get("Prince"),L.Get("Princesse")});
            royal.SelectedIndex=(int)royalRole;
            System.Windows.Automation.AutomationProperties.SetName(royal,L.Get("Rôle royal"));
            royal.SelectionChanged+=(s,e)=>royalRole=(RoyalRole)royal.SelectedIndex;
            var actions=new StackPanel();
            Action updateActions=()=>{
                generate.IsEnabled=selected!=null;
                royal.Visibility=selected!=null&&selected.id==RoyalStyleId?Visibility.Visible:Visibility.Collapsed;
            };
            actions.Children.Add(Ui.Row(generate,summary,royal));
            updateActions();
            var bottom=Ui.Card(actions,9);bottom.Margin=new Thickness(0,12,0,0);
            DockPanel.SetDock(bottom,Dock.Bottom);page.Children.Add(bottom);
            var gallery=new UniformGridAdapter();
            var tiles=new List<Tuple<Style,Button>>();
            var visuals=new List<Tuple<Border,TextBlock,TextBlock,StackPanel>>();
            foreach(var style in styles.Where(s=>category=="Tous"||s.category==category)) {
                BitmapSource example;
                if(!demos.TryGetValue(style.id,out example)) {
                    try {example=Ui.ImageFile(Path.Combine(Local.Assets,style.image));}
                    catch(Exception){example=null;}
                    demos[style.id]=example;
                }
                var art=new Image {Source=example,Stretch=Stretch.UniformToFill,HorizontalAlignment=HorizontalAlignment.Stretch};
                RenderOptions.SetBitmapScalingMode(art,BitmapScalingMode.HighQuality);
                var imageFrame=new Border {Child=example==null?(UIElement)Ui.Icon("camera",42):art,ClipToBounds=true,Height=162,Background=Ui.Tone("Background")};
                var mark=Ui.Text("●  "+L.Get(style.category),11,true);mark.Foreground=CategoryColor(style.category);
                var caption=Ui.Text(style.DisplaySummary,12,false,"Muted");
                var description=Ui.Stack(mark,Ui.Text(style.DisplayName,16,true),caption);description.Margin=new Thickness(11,7,11,0);
                visuals.Add(Tuple.Create(imageFrame,mark,caption,description));
                var cardBody=new StackPanel();cardBody.Children.Add(imageFrame);cardBody.Children.Add(description);
                var button=Ui.Button(style.DisplayName,()=>{
                    selected=style;summary.Text=style.DisplayName;updateActions();
                    foreach(var tile in tiles){
                        tile.Item2.BorderBrush=Ui.Tone(tile.Item1==style?"Focus":"Border");
                        tile.Item2.Background=Ui.Tone(tile.Item1==style?"Hover":"Surface");
                    }
                });
                button.Content=cardBody;button.HorizontalContentAlignment=HorizontalAlignment.Stretch;button.VerticalContentAlignment=VerticalAlignment.Top;
                button.ToolTip=L.Get(style.category)+" · "+style.DisplaySummary;
                button.Padding=new Thickness(3);button.Margin=new Thickness(0,0,10,10);
                if(selected==style){button.BorderBrush=Ui.Tone("Focus");button.Background=Ui.Tone("Hover");}
                tiles.Add(Tuple.Create(style,button));gallery.Children.Add(button);
            }
            var scroll=Ui.Scroll(gallery);
            Action reflow=()=>{
                bool compact=host.ActualHeight<510;
                gallery.Columns=scroll.ActualWidth>=1080?4:scroll.ActualWidth>=(compact?610:710)?3:2;
                double height=Math.Max(72,(scroll.ActualWidth-12)/gallery.Columns*2/3);
                foreach(var tile in visuals){
                    tile.Item1.Height=compact?Math.Min(74,height):height;
                    tile.Item2.Visibility=compact?Visibility.Collapsed:Visibility.Visible;
                    tile.Item3.Visibility=tile.Item2.Visibility;
                    tile.Item4.Margin=compact?new Thickness(8,3,8,0):new Thickness(11,7,11,0);
                }
                foreach(var button in filters)button.MinHeight=compact?34:46;
                generate.MinHeight=compact?36:46;
                bottom.Padding=compact?new Thickness(5,3,5,0):new Thickness(9);
                bottom.Margin=compact?new Thickness(0,5,0,0):new Thickness(0,12,0,0);
            };
            scroll.SizeChanged+=(s,e)=>reflow();
            page.Children.Add(scroll);
        }
        static FrameworkElement Progress() {
            var bar=new Grid {Height=5,Background=Ui.Tone("Border"),ClipToBounds=true};
            var shift=new TranslateTransform();
            var indicator=new Border {Width=38,HorizontalAlignment=HorizontalAlignment.Left,Background=Ui.Tone("Accent"),CornerRadius=new CornerRadius(2),RenderTransform=shift};
            bar.Children.Add(indicator);
            bar.SizeChanged+=(s,e)=>shift.BeginAnimation(TranslateTransform.XProperty,
                new DoubleAnimation(0,Math.Max(0,bar.ActualWidth-38),TimeSpan.FromSeconds(.85)) {AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever});
            bar.Unloaded+=(s,e)=>shift.BeginAnimation(TranslateTransform.XProperty,null);
            System.Windows.Automation.AutomationProperties.SetName(bar,L.Get("Traitement en cours"));
            return bar;
        }
        TextBlock ShowGenerating() {
            var page=Page("Génération",L.Get("Transformation en cours"),selected.DisplayName+"  ·  "+(settings.Simulation?L.Get("Simulation locale"):"OpenRouter"));
            var elapsed=Ui.Text("0 s",27,true);
            var cancel=Ui.Button(L.Get("Annuler"),CancelRequest,"close");
            var note=Ui.Text(settings.Simulation?L.Get("Traitement local gratuit."):L.Get("Après l’envoi, l’annulation peut ne pas interrompre le traitement chez le fournisseur."),13,false,"Muted");
            var side=Ui.Card(Ui.Stack(Ui.Text(L.Get("Temps écoulé"),12,false,"Muted"),elapsed,Progress(),note,cancel));
            side.VerticalAlignment=VerticalAlignment.Top;
            page.Children.Add(Split(PhotoStage(originalImage),side));return elapsed;
        }
        async Task StartGeneration() {
            if(busy||original==null||selected==null)return;
            bool simulate=settings.Simulation;
            bool requireZdr=true;
            string provider=simulate?"":AuthorizedProvider(out requireZdr);
            if(provider==null)return;
            var style=selected;var photo=original;
            bool success=false,restore=screen=="Résultat"&&result!=null;
            try {
                await Work(L.Get("Transformation en cours…"),async()=>{
                    using(var cancellation=new CancellationTokenSource()) {
                        generationCancel=cancellation;
                        var elapsed=ShowGenerating();
                        var clock=Stopwatch.StartNew();
                        var pulse=new DispatcherTimer {Interval=TimeSpan.FromMilliseconds(250)};
                        pulse.Tick+=(s,e)=>elapsed.Text=clock.Elapsed.TotalSeconds.ToString("0.0",L.Culture)+" s";
                        pulse.Start();
                        try {
                            if(photo.Bytes==null||photo.Bytes.Length==0)throw L.Known(new IOException(L.Get("La photo source est vide ou illisible.")));
                            Model model=null;
                            string credential=null;
                            if(!simulate) {
                                string chosen=ResolveModel(style);
                                if(!Router.ModelId(chosen))throw L.Known(new IOException(L.Get("Choisissez un modèle dans les paramètres opérateur.")));
                                credential=await Task.Run(()=>ReadGenerationCredential(),cancellation.Token);
                                if(models.Count==0)models=await Task.Run(()=>Router.Models(credential,cancellation.Token));
                                cancellation.Token.ThrowIfCancellationRequested();
                                model=models.FirstOrDefault(item=>item.Id==chosen);
                                if(model==null)throw L.Known(new IOException(L.Get("Ce modèle n’est plus disponible. Actualisez le catalogue.")));
                            }
                            var generated=await Generate(photo,style,model,provider,requireZdr,cancellation.Token,credential);
                            if(generated.Error!=null)throw L.Known(new IOException(generated.Error));
                            result=generated;
                            try {resultImage=await Task.Run(()=>Ui.Decode(generated.Photo.Bytes));}
                            catch(Exception){resultImage=null;result.Warnings.Add(L.Get("Aperçu indisponible pour cette image."));}
                            success=true;ShowResult();
                            if(result.Warnings.Count>0)Notify(string.Join(" ",result.Warnings),true);
                            else Notify(simulate?L.Get("Simulation locale terminée. Aucun appel OpenRouter."):L.Get("Transformation terminée."));
                        } finally {pulse.Stop();generationCancel=null;}
                    }
                },false);
            } finally {if(!success){if(restore)ShowResult();else ShowCatalog();}}
        }
        string ResolveModel(Style style) {
            string chosen;
            return settings.Variants.TryGetValue(style.id,out chosen)&&!string.IsNullOrWhiteSpace(chosen)?chosen:settings.Model;
        }
        string ResolvePrompt(Style style) {
            string custom;
            string prompt=settings.Prompts.TryGetValue(style.id,out custom)&&!string.IsNullOrWhiteSpace(custom)?custom:style.prompt;
            if(style.id!=RoyalStyleId)return prompt;
            switch(royalRole) {
                case RoyalRole.Prince:
                    return prompt+" Royal role: Prince for every subject. Use an elegant tailored royal jacket, sash and crown in a formal palace reception hall with carved wood or stone. Preserve each person's identity, age and gender presentation.";
                case RoyalRole.Princess:
                    return prompt+" Royal role: Princess for every subject. Use an elegant royal gown, tiara and refined accessories in a light-filled palace salon with fine textiles and tall windows. Preserve each person's identity, age and gender presentation.";
                default:
                    return prompt+" Royal role: Automatic. Follow each person's visible gender presentation in the reference photo to choose a prince's tailored royal outfit or a princess's royal gown and adapt the palace setting to suit. If the reference is ambiguous, use neutral royal tailoring and a crown. For a group, keep one coherent palace setting and adapt each outfit individually. Do not change anyone's identity or age.";
            }
        }
        string ReadGenerationCredential() {
            string credential;
            try {credential=readGenerationKey();}
            catch(InvalidOperationException error){throw L.Known(new IOException(L.Message(error,OperationFailed),error));}
            if(string.IsNullOrEmpty(credential)||credential.Any(character=>character<=32||character>=127))
                throw L.Known(new IOException(L.Get("Format de clé API invalide.")));
            return credential;
        }
        async Task<Generation> Generate(Photo photo,Style style,Model model,string provider,bool requireZdr,CancellationToken cancel,string credentialOverride=null) {
            var timer=Stopwatch.StartNew();
            bool keep=settings.Retention>0&&model!=null;
            string prompt=ResolvePrompt(style);
            var entry=new Entry {Style=style.name,StyleId=style.id,Model=model==null?"Simulation locale":model.Name,Date=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
                State="Réussi",Cost=model==null?(decimal?)0:null};
            var output=new Generation {Entry=entry};
            bool cancelled=false;
            try {
                output.Photo=await Task.Run(async()=>{
                    if(model!=null)return await Router.Edit(photo,prompt,credentialOverride??Local.Key,provider,model,entry,cancel,requireZdr).ConfigureAwait(false);
                    await Task.Delay(700,cancel).ConfigureAwait(false);
                    using(var source=Pictures.BitmapOf(photo.Bytes))
                    using(var tint=Pictures.Render(source,source.Width,source.Height,false,true))
                        return new Photo {Name=L.Get("Portrait simulé"),Bytes=Pictures.Encode(tint)};
                },cancel);
            } catch(OperationCanceledException){entry.State="Annulé";cancelled=true;}
            catch(Exception error){
                entry.State="Échec";
                output.Error=L.Message(error,"Impossible de générer ou de lire le résultat.");
            }
            if(output.Photo==null&&entry.Submitted) {
                entry.State=cancelled?"Annulation locale · facturation incertaine":"Échec · facturation incertaine";
                if(!cancelled)output.Error+=" "+L.Get("Facturation incertaine. Vérifiez l’activité OpenRouter avant de relancer.");
            }
            entry.Seconds=timer.Elapsed.TotalSeconds;
            history.Insert(0,entry);if(history.Count>300)history.RemoveRange(300,history.Count-300);
            try {await SaveHistory(false);}
            catch(Exception){output.Warnings.Add(L.Get("Impossible d’enregistrer l’historique."));}
            if(cancelled)throw new OperationCanceledException(cancel);
            if(output.Photo!=null&&model!=null) {
                if(keep) {
                    try {await Task.Run(()=>retainPhoto(output.Photo));}
                    catch(Exception){output.Warnings.Add(L.Get("Résultat disponible. La copie de conservation n’a pas pu être écrite."));}
                }
                if(!entry.Cost.HasValue&&entry.GenerationId!=null)
                    TrackCost(entry,credentialOverride,cancel);
            }
            if(output.Error!=null&&output.Warnings.Count>0)output.Error+=" "+string.Join(" ",output.Warnings);
            return output;
        }
        async Task SaveHistory(bool clear) {
            await historyGate.WaitAsync();
            try {
                var snapshot=clear?new Entry[0]:history.Select(e=>e.Snapshot()).ToArray();
                await Task.Run(()=>Local.Write("history.json",snapshot));
                if(clear)history.Clear();
            } finally {historyGate.Release();}
        }
        // Only metadata survives while the optional GET runs. Never re-open a page on completion.
        async void TrackCost(Entry entry,string credential,CancellationToken cancel) {
            try {
                decimal? amount=await Router.LookupCost(entry.GenerationId,credential,cancel);
                if(closed||!amount.HasValue||!history.Contains(entry))return;
                entry.Cost=amount;
                TextBlock label;
                if(costs.TryGetValue(entry,out label))label.Text=entry.Details;
                if(operatorOpen)RefreshHistory();
                await SaveHistory(false);
            } catch(Exception) {
                if(!closed&&costs.ContainsKey(entry))Notify(L.Get("Impossible d’enregistrer l’historique."),true);
            }
        }
        TextBlock Details(Entry entry) {
            var label=Ui.Text(entry.Details,13,false,"Muted");label.Margin=new Thickness(0,0,0,10);
            costs[entry]=label;
            return label;
        }
        void ShowResult() {
            var page=Page("Résultat",HistoryStyle(result.Entry),L.Get(result.Entry.Model));
            var labels=new DockPanel {Margin=new Thickness(0,0,0,8)};
            var after=Ui.Text(L.Get("Après"),13,true);DockPanel.SetDock(after,Dock.Right);labels.Children.Add(after);labels.Children.Add(Ui.Text(L.Get("Avant"),13,true));
            var compare=new DockPanel();DockPanel.SetDock(labels,Dock.Top);compare.Children.Add(labels);
            compare.Children.Add(resultImage==null?Ui.Card(Ui.Text(L.Get("Aperçu indisponible pour cette image."))):
                Ui.Card(new Comparison(originalImage,resultImage),0));
            var useOriginal=Ui.Check(L.Get("Utiliser l’original"));
            var buttons=Ui.Stack(Ui.Button(L.Get("Imprimer"),()=>Print(useOriginal.IsChecked==true?original:result.Photo),"print",true,true),
                Ui.Button(L.Get("Enregistrer"),()=>Export(useOriginal.IsChecked==true?original:result.Photo),"save",false,true),
                Ui.Button(L.Get("Régénérer"),async()=>{
                    selected=styles.Single(style=>style.id==result.Entry.StyleId);
                    await StartGeneration();
                },"repeat",false,true),Ui.Button(L.Get("Retour au catalogue"),ShowCatalog,"back",false,true),
                useOriginal,Ui.Button(L.Get("Terminer la session"),EndSession));
            buttons.Children.Insert(0,Details(result.Entry));
            var aside=Ui.Card(buttons,12);aside.VerticalAlignment=VerticalAlignment.Top;
            page.Children.Add(Split(compare,aside));
        }
        string AuthorizedProvider(out bool requireZdr) {
            requireZdr=settings.RequireZdr;
            if(Local.ValidProvider(settings.AdultProvider))return settings.AdultProvider;
            Notify(L.Get("Configurez le fournisseur dans les réglages opérateur."),true);
            return null;
        }
        async void Export(Photo photo) {
            if(busy)return;
            string folder=settings.Output.Length>0?settings.Output:Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            var format=Ui.Select(new[]{"JPG","PNG"});
            var share=Ui.Check(L.Get("Partage · retirer les métadonnées"),true);
            share.IsEnabled=!settings.Kiosk;
            var content=Ui.Stack(Ui.Field(L.Get("Format du fichier"),format),share,
                Ui.Text(L.Get("Sans cette option, une copie au même format conserve les données du fichier source."),12,false,"Muted"));
            var dialog=Ui.Dialog(this,L.Get("Enregistrer la photo"),content,470,340);
            content.Children.Add(Ui.Row(Ui.Button(L.Get("Continuer"),()=>dialog.DialogResult=true,"save",true),Ui.Button(L.Get("Annuler"),()=>dialog.DialogResult=false)));
            if(dialog.ShowDialog()!=true)return;
            bool png=format.SelectedIndex==1;string extension=png?".png":".jpg";
            bool strip=share.IsChecked==true;
            string file;
            try {file=Path.Combine(folder,"FAMY-"+Guid.NewGuid().ToString("N")+extension);}
            catch(Exception){Notify(L.Get("Sélectionnez un dossier Windows existant."),true);return;}
            if(!settings.Kiosk) {
                var picker=new Microsoft.Win32.SaveFileDialog {Title=L.Get("Enregistrer la photo"),FileName=Path.GetFileName(file),InitialDirectory=folder,AddExtension=true,
                    OverwritePrompt=false,DefaultExt=extension,Filter=png?"PNG|*.png":"JPG|*.jpg"};
                if(!Pick(picker))return;
                file=picker.FileName.EndsWith(extension,StringComparison.OrdinalIgnoreCase)?picker.FileName:picker.FileName+extension;
            }
            await Work(L.Get("Enregistrement…"),async()=>{
                await Task.Run(()=>{
                    Local.CheckExport(settings.Input,file);
                    Pictures.Export(photo,file,png,strip);
                });Notify(L.Get("Photo enregistrée."));
            });
        }
        async void Print(Photo photo) {
            if(busy)return;
            if(settings.Printer.Length==0){Notify(L.Get("Sélectionnez une imprimante dans les paramètres."),true);return;}
            if(settings.Kiosk&&BoothPrint.InteractiveQueue(settings.Printer)){
                Notify(L.Get("Sélectionnez une imprimante physique pour le kiosque."),true);return;
            }
            var format=Ui.Select(new[]{"10x15","A4"},settings.Format);format.MinWidth=120;
            var copies=Ui.Select(Enumerable.Range(1,10).Cast<object>());copies.MinWidth=75;
            var stage=Ui.Image(null);
            var layout=new DockPanel();
            var hint=Ui.Text(settings.Printer+"  ·  "+L.Get("La zone imprimable dépend du pilote Windows."),12,false,"Muted");
            var panel=Ui.Row(Ui.Field(L.Get("Format"),format),Ui.Field(L.Get("Exemplaires"),copies));DockPanel.SetDock(panel,Dock.Top);layout.Children.Add(panel);
            var dialog=Ui.Dialog(this,L.Get("Aperçu avant impression"),layout,630,690);
            var send=Ui.Button(L.Get("Imprimer"),()=>dialog.DialogResult=true,"print",true);send.IsEnabled=false;
            var bottom=Ui.Stack(hint,Ui.Row(send,Ui.Button(L.Get("Annuler"),()=>dialog.DialogResult=false)));
            DockPanel.SetDock(bottom,Dock.Bottom);layout.Children.Add(bottom);layout.Children.Add(Ui.Card(stage,6));
            int sequence=0;
            var rendering=new SemaphoreSlim(1);
            dialog.Closed+=(s,e)=>{sequence++;stage.Source=null;};
            Func<Task> update=async()=>{
                int id=++sequence;string paper=(string)format.SelectedItem;send.IsEnabled=false;
                await rendering.WaitAsync();
                try {
                    if(id!=sequence)return;
                    var image=await Task.Run(()=>{using(var crop=Pictures.Crop(photo,paper))return Ui.Decode(Pictures.Encode(crop));});
                    if(id==sequence){stage.Source=image;send.IsEnabled=true;}
                } catch(Exception){if(id==sequence)hint.Text=L.Get("Aperçu indisponible pour cette image.");}
                finally {rendering.Release();}
            };
            format.SelectionChanged+=async(s,e)=>await update();
            dialog.Loaded+=async(s,e)=>await update();
            if(dialog.ShowDialog()!=true||closed)return;
            string chosen=(string)format.SelectedItem;int count=(int)copies.SelectedItem;string printer=settings.Printer;
            await Work(L.Get("Envoi à l’imprimante…"),async()=>Notify(await Task.Run(()=>BoothPrint.Print(photo,printer,chosen,count))));
        }
    }
    sealed class UniformGridAdapter : System.Windows.Controls.Primitives.UniformGrid {public UniformGridAdapter(){Columns=3;}}
}
