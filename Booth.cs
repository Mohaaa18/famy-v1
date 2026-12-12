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
            if(!(args.Length==2&&(args[0]=="--core-test"||args[0]=="--virtual-print-test"||args[0]=="--verify")))
                L.Load(Local.Root);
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
                    return application.Run(new Booth());
                }
            } catch(Exception error) {
                if(args.Length==2&&(args[0]=="--verify"||args[0]=="--core-test")){
                    Directory.CreateDirectory(args[1]);File.WriteAllText(Path.Combine(args[1],"startup-error.log"),error.ToString());return 1;
                }
                MessageBox.Show(L.Get("FAMY AI n’a pas pu démarrer. Vérifiez le dossier de données et les droits du compte Windows."),"FAMY AI");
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
        enum Audience { Unspecified, Adults, IncludesMinor }

        Settings settings;
        readonly List<Style> styles;
        List<Entry> history;
        List<Model> models=new List<Model>();
        Photo original;
        BitmapSource originalImage,resultImage;
        Generation result;
        Style selected;
        RoyalRole royalRole;
        Audience generationAudience;
        bool generationAuthorized;
        readonly Func<string> readGenerationKey;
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
            Directory.CreateDirectory(Local.Photos);
            settings=LoadData("settings.json",new Settings());
            history=LoadData("history.json",new List<Entry>());
            inbox=new CaptureInbox();
            styles=Local.Json.Deserialize<List<Style>>(File.ReadAllText(Path.Combine(Local.Assets,"modes.json")));
            if(styles==null||styles.Count==0||styles.Any(style=>style==null||string.IsNullOrWhiteSpace(style.id))||
                styles.Select(style=>style.id).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=styles.Count)
                throw L.Known(new IOException(L.Get("Catalogue invalide.")));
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
            Closed+=(s,e)=>monitor.Stop();
            monitor.Tick+=async(s,e)=>await Scan();
            Router.Initialize();
            if(!verification)monitor.Start();
            ApplyKiosk();
            SetKeyStatus();
            ShowHome();
            if(noticeText.Length>0)Notify(noticeText,true);
        }
        T LoadData<T>(string file,T fallback) {
            try{return Local.Read(file,fallback);}
            catch(Exception error) {
                if(!(error is IOException||error is ArgumentException||error is InvalidOperationException))throw;
                noticeText=L.Format("Lecture impossible de {0}. Les valeurs par défaut sont utilisées pour cette ouverture.",file);
                return fallback;
            }
        }
        void SetKeyStatus() {
            if(Local.HasEnvironmentKey){apiState="Clé fournie par l’environnement";return;}
            apiState="Clé non configurée";
            if(!Local.HasKey)return;
            try {var saved=Local.Key;apiState=saved.Length>0?"Clé enregistrée":"Clé non configurée";}
            catch(IOException) {apiState="Clé enregistrée illisible";}
            catch(UnauthorizedAccessException) {apiState="Accès à la clé refusé par Windows";}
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
                if(generationCancel!=null&&Ui.Confirm(this,L.Get("Annuler la demande ?"),L.Get("Une demande déjà reçue par OpenRouter peut être facturée."),L.Get("Annuler la demande")))
                    generationCancel.Cancel();
                return;
            }
            if(settings.Kiosk&&!operatorOpen) {args.Cancel=true;Notify(L.Get("Ouvrez les paramètres opérateur pour fermer FAMY AI."),true);}
        }
        void Notify(string message,bool error=false) {
            noticeText=message;notice.Text=message;notice.Foreground=error?Ui.Color("#FFD0C3"):Ui.Tone("Muted");
        }
        async Task Work(string label,Func<Task> action,bool useHostLock=true) {
            if(busy)return;
            busy=true;openOperator.IsEnabled=false;
            if(useHostLock)host.IsEnabled=false;
            Notify(label);
            try {await action();}
            catch(OperationCanceledException) {Notify(L.Get("Demande annulée. Si elle a été envoyée, vérifiez l’activité OpenRouter avant de relancer."));}
            catch(InvalidDataException error) {Notify(L.Message(error,OperationFailed),true);}
            catch(IOException error) {Notify(L.Message(error,OperationFailed),true);}
            catch(UnauthorizedAccessException) {Notify(L.Get("Accès refusé par Windows. Vérifiez les permissions du fichier ou du dossier."),true);}
            catch(Exception) {Notify(L.Get(OperationFailed),true);}
            finally {busy=false;openOperator.IsEnabled=true;host.IsEnabled=true;}
        }
        DockPanel Page(string name,string title,string subtitle,params FrameworkElement[] actions) {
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
            var body=Ui.Text(L.Get("Importez un JPG, JPEG ou PNG, ou récupérez une capture LumaBooth."),14,false,"Muted");body.TextAlignment=TextAlignment.Center;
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
                actions.Add(Ui.Text(original.Name,15,true));
                actions.Add(Ui.Button(L.Get("Choisir un style"),()=>{category="Tous";ShowCatalog();},"next",true,true));
            }
            actions.Add(Ui.Button(L.Get("Importer une photo"),Import,"folder",original==null,true));
            var latestText=Ui.Text(L.Get("Dernière photo LumaBooth"),14,true);
            var latest=Ui.Button("",Latest,"camera",false,true);
            ((DockPanel)latest.Content).Children.RemoveAt(1);((DockPanel)latest.Content).Children.Add(latestText);
            System.Windows.Automation.AutomationProperties.SetName(latest,L.Get("Dernière photo LumaBooth"));
            actions.Add(latest);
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
                apiBadge.Text=settings.Simulation?L.Get("Simulation locale · 0 USD"):"OpenRouter · "+L.Get(apiState);
                apiBadge.Foreground=settings.Simulation?Ui.Tone("Focus"):Ui.Tone("Muted");
                watchBadge.Text=settings.Input.Length==0?L.Get("LumaBooth · dossier non configuré"):"LumaBooth · "+L.Get(watchState.Length==0?"surveillance active":watchState);
            };
            refreshHome();
        }
        async Task Accept(Photo photo) {
            var bitmap=await Task.Run(()=>Ui.Decode(photo.Bytes));
            original=photo;originalImage=bitmap;result=null;resultImage=null;selected=null;category="Tous";
            ResetPhotoOptions();
            ShowHome();
            Notify(L.Get("Photo chargée. Sélectionnez un style."));
        }
        void EndSession() {
            original=null;originalImage=null;result=null;resultImage=null;selected=null;
            ResetPhotoOptions();ShowHome();Notify(L.Get("Session terminée."));
        }
        void ResetPhotoOptions() {
            royalRole=RoyalRole.Automatic;
            generationAudience=Audience.Unspecified;
            generationAuthorized=false;
        }
        async void Import() {
            if(busy)return;
            var picker=new Microsoft.Win32.OpenFileDialog {Filter=L.Get("Photos JPEG et PNG|*.jpg;*.jpeg;*.png"),CheckFileExists=true,Title=L.Get("Importer une photo")};
            if(picker.ShowDialog(this)!=true)return;
            await Work(L.Get("Lecture de la photo…"),async()=>await Accept(await Task.Run(()=>Pictures.Load(picker.FileName))));
        }
        async void Latest() {
            string folder=settings.Input;
            await Work(L.Get("Recherche de la dernière capture…"),async()=>{
                var photo=await Task.Run(()=>inbox.Take(folder,true));
                queued=inbox.Count;
                if(photo==null)throw L.Known(new IOException(L.Get("Aucune capture complète et lisible dans ce dossier.")));
                await Accept(photo);
            });
        }
        async Task Scan() {
            if(watching)return;
            watching=true;
            string folder=settings.Input;
            try {
                if((DateTime.UtcNow-lastCleanup).TotalHours>=1) {
                    lastCleanup=DateTime.UtcNow;int retention=settings.Retention;
                    try{await Task.Run(()=>Local.Purge(retention,false));}
                    catch(IOException){Notify(L.Get("Certaines copies locales n’ont pas pu être purgées."),true);}
                }
                if(folder.Length==0)return;
                await Task.Run(()=>inbox.Scan(folder));
                if(folder!=settings.Input)return;
                watchState="surveillance active";queued=inbox.Count;
                if(queued>0&&original==null&&!operatorOpen&&!busy){
                    await Work(L.Get("Chargement de la capture LumaBooth…"),async()=>{
                        var photo=await Task.Run(()=>inbox.Take(folder,false));
                        queued=inbox.Count;
                        if(photo!=null)await Accept(photo);
                    });
                }
            } catch(IOException) {watchState="dossier inaccessible";}
            catch(UnauthorizedAccessException) {watchState="accès au dossier refusé";}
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
            FrameworkElement permission=null;
            Action updateActions=()=>{
                generate.IsEnabled=selected!=null&&(settings.Simulation||generationAuthorized);
                royal.Visibility=selected!=null&&selected.id==RoyalStyleId?Visibility.Visible:Visibility.Collapsed;
                if(permission!=null)permission.Visibility=selected==null?Visibility.Collapsed:Visibility.Visible;
            };
            if(!settings.Simulation&&original!=null) {
                permission=GenerationAuthorization(updateActions);
                actions.Children.Add(permission);
            }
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
                    example=Ui.ImageFile(Path.Combine(Local.Assets,style.image));
                    demos[style.id]=example;
                }
                var art=new Image {Source=example,Stretch=Stretch.UniformToFill,HorizontalAlignment=HorizontalAlignment.Stretch};
                RenderOptions.SetBitmapScalingMode(art,BitmapScalingMode.HighQuality);
                var imageFrame=new Border {Child=art,ClipToBounds=true,Height=162,Background=Ui.Tone("Background")};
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
            var cancel=Ui.Button(L.Get("Annuler"),()=>{if(generationCancel!=null)generationCancel.Cancel();},"close");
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
            bool success=false;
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
                                if(string.IsNullOrWhiteSpace(chosen))throw L.Known(new IOException(L.Get("Choisissez un modèle dans les paramètres opérateur.")));
                                credential=await Task.Run(()=>ReadGenerationCredential(),cancellation.Token);
                                if(models.Count==0)models=await Task.Run(()=>Router.Models(credential,cancellation.Token));
                                cancellation.Token.ThrowIfCancellationRequested();
                                model=models.FirstOrDefault(item=>item.Id==chosen);
                                if(model==null)throw L.Known(new IOException(L.Get("Ce modèle n’est plus disponible. Actualisez le catalogue.")));
                            }
                            var generated=await Generate(photo,style,model,provider,requireZdr,cancellation.Token,credential);
                            if(generated.Error!=null)throw L.Known(new IOException(generated.Error));
                            resultImage=await Task.Run(()=>Ui.Decode(generated.Photo.Bytes));
                            result=generated;success=true;ShowResult();Notify(simulate?L.Get("Simulation locale terminée. Aucun appel OpenRouter."):L.Get("Transformation terminée."));
                        } finally {pulse.Stop();generationCancel=null;}
                    }
                },false);
            } finally {if(!success)ShowCatalog();}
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
            int retention=settings.Retention;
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
                cancel.ThrowIfCancellationRequested();
                if(retention>0&&model!=null)
                    await Task.Run(()=>Local.WriteBytes(Path.Combine(Local.Photos,"FAMY-"+Guid.NewGuid().ToString("N")+".jpg"),output.Photo.Bytes));
            } catch(OperationCanceledException){entry.State="Annulé";cancelled=true;}
            catch(IOException error){
                if(output.Photo!=null)Notify(L.Get("Résultat disponible. La copie de conservation n’a pas pu être écrite."),true);
                else {entry.State="Échec";output.Error=L.Message(error,"Impossible de générer ou de lire le résultat.");}
            } catch(Exception){entry.State="Échec";output.Error=L.Get("Impossible de générer ou de lire le résultat.");}
            entry.Seconds=timer.Elapsed.TotalSeconds;
            history.Insert(0,entry);if(history.Count>300)history.RemoveRange(300,history.Count-300);
            var snapshot=history.ToArray();
            try {await Task.Run(()=>Local.Write("history.json",snapshot));}
            catch(IOException){Notify(L.Get("Impossible d’enregistrer l’historique."),true);}
            catch(UnauthorizedAccessException){Notify(L.Get("Accès refusé à l’historique."),true);}
            if(cancelled)cancel.ThrowIfCancellationRequested();
            return output;
        }
        void ShowResult() {
            var page=Page("Résultat",HistoryStyle(result.Entry),L.Get(result.Entry.Model)+"  ·  "+result.Entry.Details);
            var labels=new DockPanel {Margin=new Thickness(0,0,0,8)};
            var after=Ui.Text(L.Get("Après"),13,true);DockPanel.SetDock(after,Dock.Right);labels.Children.Add(after);labels.Children.Add(Ui.Text(L.Get("Avant"),13,true));
            var compare=new DockPanel();DockPanel.SetDock(labels,Dock.Top);compare.Children.Add(labels);
            compare.Children.Add(Ui.Card(new Comparison(originalImage,resultImage),0));
            var useOriginal=Ui.Check(L.Get("Utiliser l’original"));
            var buttons=Ui.Stack(Ui.Button(L.Get("Imprimer"),()=>Print(useOriginal.IsChecked==true?original:result.Photo),"print",true,true),
                Ui.Button(L.Get("Enregistrer"),()=>Export(useOriginal.IsChecked==true?original:result.Photo),"save",false,true),
                Ui.Button(L.Get("Régénérer"),async()=>await StartGeneration(),"repeat",false,true),Ui.Button(L.Get("Retour au catalogue"),ShowCatalog,"back",false,true),
                useOriginal,Ui.Button(L.Get("Terminer la session"),EndSession));
            if(result.Entry.Model=="Simulation locale")buttons.Children.Insert(0,Ui.Text(L.Get("Simulation locale · 0 USD"),13,true,"Focus"));
            var aside=Ui.Card(buttons,12);aside.VerticalAlignment=VerticalAlignment.Top;
            page.Children.Add(Split(compare,aside));
        }
        string SelectedProvider() {
            if(generationAudience==Audience.Adults)return settings.AdultProvider;
            return generationAudience==Audience.IncludesMinor?settings.MinorProvider:"";
        }
        string AuthorizedProvider(out bool requireZdr) {
            requireZdr=generationAudience!=Audience.Adults;
            string provider=SelectedProvider();
            if(original!=null&&generationAuthorized&&!string.IsNullOrWhiteSpace(provider))return provider;
            Notify(L.Get("Renseignez l’autorisation et vérifiez le fournisseur pour cette photo."),true);
            return null;
        }
        FrameworkElement GenerationAuthorization(Action changed=null) {
            var selector=Ui.Select(new[]{L.Get("Autorisation pour cette photo"),L.Get("Adultes uniquement, avec leur accord"),L.Get("Mineur présent, autorisation parentale obtenue")});
            selector.SelectedIndex=(int)generationAudience;
            System.Windows.Automation.AutomationProperties.SetName(selector,L.Get("Autorisation pour cette photo"));
            var accept=Ui.Check(L.Get("J’autorise l’envoi et les frais éventuels"),generationAuthorized);
            System.Windows.Automation.AutomationProperties.SetName(accept,L.Get("Autoriser l’envoi et les frais"));
            var details=Ui.Text("",12,false,"Muted");
            Action refresh=()=>{
                string provider=SelectedProvider();
                accept.IsEnabled=!string.IsNullOrWhiteSpace(provider);
                string message=L.Get("La photo et le prompt seront transmis à OpenRouter et à son fournisseur. Chaque demande peut être facturée.");
                if(generationAudience!=Audience.Unspecified&&!accept.IsEnabled)message=L.Get("Aucun fournisseur validé pour cette autorisation.");
                if(accept.IsEnabled)message+=" "+L.Format("Fournisseur autorisé · {0}.",provider);
                if(accept.IsEnabled&&generationAudience==Audience.Adults)message+=" "+L.Get("Il peut conserver la photo.");
                details.Text=message;
                if(changed!=null)changed();
            };
            selector.SelectionChanged+=(s,e)=>{
                generationAudience=(Audience)selector.SelectedIndex;
                generationAuthorized=false;
                accept.IsChecked=false;
                refresh();
            };
            accept.Checked+=(s,e)=>{generationAuthorized=accept.IsEnabled;if(changed!=null)changed();};
            accept.Unchecked+=(s,e)=>{generationAuthorized=false;if(changed!=null)changed();};
            var panel=new StackPanel();
            panel.Children.Add(details);
            panel.Children.Add(Ui.Row(selector,accept));
            refresh();
            return panel;
        }
        async void Export(Photo photo) {
            if(busy)return;
            string folder=settings.Output.Length>0?settings.Output:Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);
            var format=Ui.Select(new[]{"JPG","PNG"});
            var content=Ui.Stack(Ui.Field(L.Get("Format du fichier"),format));
            var dialog=Ui.Dialog(this,L.Get("Enregistrer la photo"),content,450,235);
            content.Children.Add(Ui.Row(Ui.Button(L.Get("Continuer"),()=>dialog.DialogResult=true,"save",true),Ui.Button(L.Get("Annuler"),()=>dialog.DialogResult=false)));
            if(dialog.ShowDialog()!=true)return;
            bool png=format.SelectedIndex==1;string extension=png?".png":".jpg";
            string file=Path.Combine(folder,"FAMY-"+Guid.NewGuid().ToString("N")+extension);
            if(!settings.Kiosk) {
                var picker=new Microsoft.Win32.SaveFileDialog {Title=L.Get("Enregistrer la photo"),FileName=Path.GetFileName(file),InitialDirectory=folder,AddExtension=true,
                    OverwritePrompt=false,DefaultExt=extension,Filter=png?"PNG|*.png":"JPG|*.jpg"};
                if(picker.ShowDialog(this)!=true)return;
                file=picker.FileName.EndsWith(extension,StringComparison.OrdinalIgnoreCase)?picker.FileName:picker.FileName+extension;
            }
            await Work(L.Get("Enregistrement…"),async()=>{
                if(settings.Input.Length>0&&Local.Inside(settings.Input,file))throw L.Known(new IOException(L.Get("Enregistrez hors du dossier des originaux LumaBooth.")));
                await Task.Run(()=>Pictures.Export(photo,file,png));Notify(L.Get("Photo enregistrée."));
            });
        }
        async void Print(Photo photo) {
            if(busy)return;
            if(settings.Printer.Length==0){Notify(L.Get("Sélectionnez une imprimante dans les paramètres."),true);return;}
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
            Func<Task> update=async()=>{
                int id=++sequence;string paper=(string)format.SelectedItem;send.IsEnabled=false;
                try {
                    var image=await Task.Run(()=>{using(var crop=Pictures.Crop(photo,paper))return Ui.Decode(Pictures.Encode(crop));});
                    if(id==sequence){stage.Source=image;send.IsEnabled=true;}
                } catch(Exception){if(id==sequence)hint.Text=L.Get("Aperçu indisponible pour cette image.");}
            };
            format.SelectionChanged+=async(s,e)=>await update();
            dialog.Loaded+=async(s,e)=>await update();
            if(dialog.ShowDialog()!=true)return;
            string chosen=(string)format.SelectedItem;int count=(int)copies.SelectedItem;string printer=settings.Printer;
            await Work(L.Get("Envoi à l’imprimante…"),async()=>Notify(await Task.Run(()=>BoothPrint.Print(photo,printer,chosen,count))));
        }
    }
    sealed class UniformGridAdapter : System.Windows.Controls.Primitives.UniformGrid {public UniformGridAdapter(){Columns=3;}}
}
