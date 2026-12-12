using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Famy {
    sealed partial class Booth {
        readonly string[] settingSections={"OpenRouter","LumaBooth","Modèles IA","Styles et prompts","Impression","Comparateur","Historique","Accès et données"};
        Action<string> selectSection;
        TextBlock keyStatus;
        WrapPanel compareCards;
        StackPanel historyRows;
        PasswordBox keyDraft;
        TextBox keyVisible;
        Button keyMask;
        ComboBox primaryModel,styleModel;
        StackPanel comparisonOptions;
        readonly List<Tuple<Model,CheckBox>> comparisonSelection=new List<Tuple<Model,CheckBox>>();
        void ReleaseOperator() {
            ClearDraft();
            if(compareCards!=null)compareCards.Children.Clear();
            comparisonSelection.Clear();
            selectSection=null;compareCards=null;historyRows=null;comparisonOptions=null;
            keyStatus=null;keyDraft=null;keyVisible=null;keyMask=null;
            primaryModel=null;styleModel=null;
            SetKeyStatus();
        }
        async void OpenOperator() {
            if(busy||operatorOpen)return;
            if(DateTime.UtcNow<retry){Notify(L.Get("Patientez avant de réessayer votre code opérateur."),true);return;}
            if(!string.IsNullOrEmpty(settings.PinHash)){
                var pin=new PasswordBox {MaxLength=12};
                var content=Ui.Stack(Ui.Field(L.Get("Code à 6–12 chiffres"),pin));
                var dialog=Ui.Dialog(this,L.Get("Accès opérateur"),content,430,230);
                var button=Ui.Button(L.Get("Déverrouiller"),()=>dialog.DialogResult=true,"shield",true);button.IsDefault=true;
                content.Children.Add(Ui.Row(button,Ui.Button(L.Get("Annuler"),()=>dialog.DialogResult=false)));
                dialog.Loaded+=(s,e)=>pin.Focus();
                if(dialog.ShowDialog()!=true){pin.Clear();return;}
                string value=pin.Password;pin.Clear();
                bool valid=false;
                await Work(L.Get("Vérification du code…"),async()=>valid=await Task.Run(()=>ConstantPin(value,settings.PinSalt,settings.PinHash)));
                if(!valid){
                    if(++failures>=4){retry=DateTime.UtcNow.AddSeconds(30);failures=0;}
                    Notify(L.Get("Code opérateur incorrect."),true);return;
                }
            }
            failures=0;Activity();Notify("");ShowOperator();
        }
        static bool ConstantPin(string value,string salt,string expected) {
            try{
                if(!Regex.IsMatch(value,@"\A[0-9]{6,12}\z"))return false;
                string hash=Local.HashPin(value,salt);
                if(hash.Length!=expected.Length)return false;
                int mismatch=0;for(int i=0;i<hash.Length;i++)mismatch|=hash[i]^expected[i];
                return mismatch==0;
            }catch(FormatException){return false;}
        }
        void ClearDraft() {
            if(keyDraft!=null)keyDraft.Clear();
            if(keyVisible!=null){keyVisible.Clear();keyVisible.Visibility=Visibility.Collapsed;}
            if(keyDraft!=null)keyDraft.Visibility=Visibility.Visible;
            if(keyMask!=null) {
                ((TextBlock)keyMask.Content).Text=L.Get("Afficher la saisie");
                System.Windows.Automation.AutomationProperties.SetName(keyMask,L.Get("Afficher la saisie"));
            }
        }
        string DraftKey() {return (keyVisible.Visibility==Visibility.Visible?keyVisible.Text:keyDraft.Password).Trim();}
        void MaskDraft() {
            if(keyVisible==null||keyVisible.Visibility!=Visibility.Visible)return;
            keyDraft.Password=keyVisible.Text;keyVisible.Clear();
            keyVisible.Visibility=Visibility.Collapsed;keyDraft.Visibility=Visibility.Visible;
            ((TextBlock)keyMask.Content).Text=L.Get("Afficher la saisie");
            System.Windows.Automation.AutomationProperties.SetName(keyMask,L.Get("Afficher la saisie"));
        }
        void UpdateKeyStatus(string state, string details=null) {
            apiState=state;
            keyStatus.Text=details==null?L.Get(state):L.Get(state)+" · "+details;
            keyStatus.Foreground=Ui.Tone(state=="Clé invalide"||state=="Erreur de connexion"?"Muted":"Focus");
        }
        Button FolderButton(TextBox field) {
            return Ui.Button(L.Get("Parcourir"),()=>{
                var picker=new Microsoft.Win32.OpenFileDialog {CheckFileExists=false,CheckPathExists=true,ValidateNames=false,
                    FileName=L.Get("Sélectionner ce dossier"),Title=L.Get("Ouvrez le dossier et validez")};
                if(Directory.Exists(field.Text))picker.InitialDirectory=field.Text;
                if(Pick(picker))field.Text=Path.GetDirectoryName(picker.FileName);
            },"folder");
        }
        static FrameworkElement FieldAndButton(string label,TextBox input,Button action) {
            var row=new DockPanel();DockPanel.SetDock(action,Dock.Right);action.Margin=new Thickness(9,0,0,0);row.Children.Add(action);row.Children.Add(input);
            System.Windows.Automation.AutomationProperties.SetName(input,label);
            return Ui.Field(label,row);
        }
        void UpdateModelChoices(ComboBox selector,string id,bool inherit) {
            selector.Items.Clear();
            var empty=new Model {Id="",Name=inherit?L.Get("Utiliser le modèle par défaut"):L.Get("Sélectionner un modèle")};
            selector.Items.Add(empty);
            foreach(var model in models)selector.Items.Add(model);
            selector.SelectedItem=models.FirstOrDefault(model=>model.Id==id)??empty;
        }
        string HistoryStyle(Entry entry) {
            if(L.Language!="en")return entry.Style;
            var style=styles.FirstOrDefault(item=>item.id==entry.StyleId||item.name==entry.Style);
            return style==null?L.Get(entry.Style):style.DisplayName;
        }
        void RefreshHistory() {
            if(historyRows==null)return;
            historyRows.Children.Clear();
            if(history.Count==0){historyRows.Children.Add(Ui.Text(L.Get("Aucune génération enregistrée."),14,false,"Muted"));return;}
            foreach(var entry in history) {
                var card=Ui.Card(Ui.Stack(Ui.Text(HistoryStyle(entry)+" · "+L.Get(entry.State),15,true),
                    Ui.Text(L.Get(entry.Model)+"  ·  "+entry.Details,13),Ui.Text(entry.Date+(entry.GenerationId==null?"":"  ·  "+entry.GenerationId),12,false,"Muted")),11);
                card.Margin=new Thickness(0,0,0,8);historyRows.Children.Add(card);
            }
        }
        void AddComparison(Generation item,BitmapSource bitmap) {
            var title=Ui.Text(item.Entry.Model,14,true);
            var card=Ui.Card(Ui.Stack(Details(item.Entry)),10);
            var body=(StackPanel)card.Child;
            if(bitmap!=null){var image=Ui.Image(bitmap);image.Height=148;body.Children.Insert(0,image);}
            body.Children.Insert(0,title);
            if(item.Error!=null)body.Children.Add(Ui.Text(item.Error,13));
            foreach(string warning in item.Warnings)body.Children.Add(Ui.Text(warning,12));
            if(item.Photo!=null)body.Children.Add(Ui.Row(Ui.Button(L.Get("Enregistrer"),()=>Export(item.Photo)),Ui.Button(L.Get("Imprimer"),()=>Print(item.Photo))));
            card.Width=190;card.Margin=new Thickness(0,0,8,8);compareCards.Children.Add(card);
        }
        async Task RunComparison(Photo photo,Style mode,Model[] list,string provider,string credentialOverride=null,bool requireZdr=true) {
            await Work(L.Get("Comparaison en cours…"),async()=>{
                if(!Local.ValidProvider(provider)||list.Length<2||list.Length>4||list.Any(m=>m==null||!Router.ModelId(m.Id)))
                    throw L.Known(new IOException(L.Get("Vérifiez la clé, le fournisseur et le modèle.")));
                costs.Clear();compareCards.Children.Clear();
                using(var cancellation=new CancellationTokenSource()) {
                    generationCancel=cancellation;
                    try {
                        if(photo.Bytes==null||photo.Bytes.Length==0)throw L.Known(new IOException(L.Get("La photo source est vide ou illisible.")));
                        string credential=credentialOverride??await Task.Run(()=>ReadGenerationCredential(),cancellation.Token);
                        foreach(var model in list){
                            cancellation.Token.ThrowIfCancellationRequested();
                            Notify(L.Format("Comparaison · {0}",model.Name));
                            var result=await Generate(photo,mode,model,provider,requireZdr,cancellation.Token,credential);
                            BitmapSource image=null;
                            if(result.Photo!=null) {
                                try {image=await Task.Run(()=>Ui.Decode(result.Photo.Bytes,640));}
                                catch(Exception){result.Warnings.Add(L.Get("Aperçu indisponible pour cette image."));}
                            }
                            AddComparison(result,image);
                            if(result.Error!=null){Notify(result.Error,true);return;}
                        }
                        Notify(L.Get("Comparaison terminée."));
                    } finally {generationCancel=null;RefreshHistory();}
                }
            });
        }
        string VerifyDirectory(string text) {
            string value=text.Trim();
            if(value.Length==0)return "";
            if(!Path.IsPathRooted(value)||!Directory.Exists(value))throw L.Known(new IOException(L.Get("Sélectionnez un dossier Windows existant.")));
            Local.ValidateFolder(value);
            return Path.GetFullPath(value).TrimEnd(Path.AltDirectorySeparatorChar);
        }
        void ShowOperator() {
            var page=Page("Paramètres",L.Get("Paramètres"),L.Get("Réglages réservés à l’opérateur."),
                Ui.Button(L.Get("Retour à la photo"),()=>{Activity();ShowHome();},"back"));
            var editor=new Grid();
            editor.ColumnDefinitions.Add(new ColumnDefinition {Width=new GridLength(166)});
            editor.ColumnDefinitions.Add(new ColumnDefinition());
            var menu=new StackPanel();
            var menus=new Dictionary<string,Button>();
            foreach(var item in settingSections){
                string label=item;
                var trigger=Ui.Button(L.Get(label),()=>selectSection(label),null,false,true);trigger.MinHeight=42;trigger.Margin=new Thickness(0,0,0,7);
                menus[label]=trigger;menu.Children.Add(trigger);
            }
            var verticalMenu=Ui.Scroll(menu);verticalMenu.Margin=new Thickness(0,0,13,0);editor.Children.Add(verticalMenu);
            var detail=new DockPanel();Grid.SetColumn(detail,1);editor.Children.Add(detail);
            var saveBox=new Border {Padding=new Thickness(0,9,0,0),BorderBrush=Ui.Tone("Border"),BorderThickness=new Thickness(0,1,0,0)};
            DockPanel.SetDock(saveBox,Dock.Bottom);detail.Children.Add(saveBox);
            var viewer=Ui.Scroll(new StackPanel());detail.Children.Add(viewer);page.Children.Add(editor);
            var content=new Dictionary<string,FrameworkElement>();
            var heading=new Dictionary<string,string> {
                {"OpenRouter",L.Get("Clé, connexion et règles de transfert")},{"LumaBooth",L.Get("Surveillance des photos originales")},
                {"Modèles IA",L.Get("Catalogue des modèles compatibles")},{"Styles et prompts",L.Get("Instructions par style")},
                {"Impression",L.Get("File Windows, papier et dossier des exports")},{"Comparateur",L.Get("Comparer sur la même photo")},
                {"Historique",L.Get("Générations, durées et coûts")},{"Accès et données",L.Get("Mode kiosque et conservation")}
            };
            foreach(var item in settingSections) {
                var Intro=Ui.Stack(Ui.Text(L.Get(item),24,true),Ui.Text(heading[item],13,false,"Muted"));
                content[item]=Intro;
            }
            Action<string,FrameworkElement> add=(section,element)=>{
                var card=Ui.Card(element,14);card.Margin=new Thickness(0,0,0,12);
                ((StackPanel)content[section]).Children.Add(card);
            };

            keyDraft=new PasswordBox {MaxLength=500};
            keyVisible=Ui.Input();keyVisible.IsUndoEnabled=false;keyVisible.MaxLength=500;keyVisible.Visibility=Visibility.Collapsed;
            System.Windows.Automation.AutomationProperties.SetName(keyDraft,L.Get("Nouvelle clé API"));
            System.Windows.Automation.AutomationProperties.SetName(keyVisible,L.Get("Nouvelle clé API"));
            var entryGrid=new Grid();entryGrid.Children.Add(keyDraft);entryGrid.Children.Add(keyVisible);
            keyStatus=Ui.Text(L.Get(apiState),15,true,"Focus");
            keyMask=Ui.Button(L.Get("Afficher la saisie"),()=>{
                bool show=keyVisible.Visibility!=Visibility.Visible;
                if(show){keyVisible.Text=keyDraft.Password;keyDraft.Clear();}
                else {keyDraft.Password=keyVisible.Text;keyVisible.Clear();}
                keyVisible.Visibility=show?Visibility.Visible:Visibility.Collapsed;
                keyDraft.Visibility=show?Visibility.Collapsed:Visibility.Visible;
                ((TextBlock)keyMask.Content).Text=show?L.Get("Masquer la saisie"):L.Get("Afficher la saisie");
                System.Windows.Automation.AutomationProperties.SetName(keyMask,((TextBlock)keyMask.Content).Text);
            });
            Action populateAfterKeyChange=null;
            var saveKey=Ui.Button(L.Get("Enregistrer la clé"),async()=>{
                string next=DraftKey();
                if(next.Length==0){UpdateKeyStatus(apiState,L.Get("saisissez une clé pour la remplacer"));return;}
                if(Local.HasSavedKey&&!Ui.Confirm(this,L.Get("Remplacer la clé ?"),L.Get("La clé actuellement enregistrée sera remplacée pour ce compte Windows."),L.Get("Remplacer")))return;
                await Work(L.Get("Enregistrement sécurisé…"),async()=>{
                    await Task.Run(()=>Local.StoreKey(next,false));ClearDraft();models.Clear();
                    UpdateKeyStatus(Local.HasEnvironmentKey?"Clé fournie par l’environnement":"Clé enregistrée");
                    populateAfterKeyChange();
                    Notify(L.Get("Clé enregistrée avec Windows DPAPI."));
                });
            },null,true);
            var testKey=Ui.Button(L.Get("Tester la connexion"),async()=>{
                string next=DraftKey();
                await Work(L.Get("Test non facturé de la connexion…"),async()=>{
                    if(next.Length==0&&!Local.HasKey){UpdateKeyStatus("Clé non configurée");Notify(L.Get("Saisissez ou enregistrez une clé."),true);return;}
                    var target=next.Length>0?L.Get("saisie en cours"):
                        Local.HasEnvironmentKey?Local.KeyEnvironmentVariable:L.Get("clé enregistrée");
                    try{
                        string response=await Task.Run(()=>Router.CheckKey(next.Length==0?Local.Key:next));
                        UpdateKeyStatus("Connexion réussie",target);Notify(response);
                    }
                    catch(RouterError error){UpdateKeyStatus(error.Status==401?"Clé invalide":"Erreur de connexion",target);Notify(error.Message,true);}
                    catch(IOException error){UpdateKeyStatus("Clé enregistrée inaccessible",target);Notify(L.Message(error,"Clé enregistrée inaccessible"),true);}
                    catch(UnauthorizedAccessException){UpdateKeyStatus("Clé enregistrée inaccessible",target);Notify(L.Get("Windows a refusé l’accès au fichier de clé (0x80070005)."),true);}
                    catch(FormatException){UpdateKeyStatus("Clé invalide",target);Notify(L.Get("Collez une seule clé API sans espaces."),true);}
                });
            });
            var removeKey=Ui.Button(L.Get("Supprimer la clé"),async()=>{
                if(!Local.HasSavedKey){UpdateKeyStatus(Local.HasEnvironmentKey?"Clé fournie par l’environnement":"Clé non configurée");return;}
                if(!Ui.Confirm(this,L.Get("Supprimer la clé ?"),L.Get("Cette action efface la clé API de ce compte Windows."),L.Get("Supprimer la clé")))return;
                await Work(L.Get("Suppression de la clé…"),async()=>{
                    await Task.Run(()=>Local.StoreKey("",true));ClearDraft();models.Clear();
                    UpdateKeyStatus(Local.HasEnvironmentKey?"Clé fournie par l’environnement":"Clé non configurée");
                    populateAfterKeyChange();
                    Notify(L.Get(Local.HasEnvironmentKey?"Clé locale supprimée. OPENROUTER_API_KEY reste active.":"Clé supprimée du stockage local."));
                });
            });
            var keyControls=Ui.Stack(keyStatus,Ui.Field(L.Get("Nouvelle clé API"),entryGrid),Ui.Row(keyMask,saveKey,testKey,removeKey),
                Ui.Text(L.Get("Le test utilise la saisie en cours si elle est renseignée. L’enregistrement et la suppression sont des actions séparées."),12,false,"Muted"));
            add("OpenRouter",keyControls);
            var adult=Ui.Input(settings.AdultProvider);
            var zdr=Ui.Check(L.Get("Exiger le routage ZDR"),settings.RequireZdr);
            var simulation=Ui.Check(L.Get("Simulation gratuite locale"),settings.Simulation);
            add("OpenRouter",Ui.Stack(Ui.Field(L.Get("Fournisseur validé · adultes"),adult),zdr,simulation,
                Ui.Text(L.Get("Adultes autorisés en amont uniquement. Indiquez le provider_tag exact. Chaque génération réelle peut être facturée. Vérifiez aussi les règles de rétention du compte OpenRouter."),13,false,"Muted")));
            var input=Ui.Input(settings.Input);
            add("LumaBooth",Ui.Stack(Ui.Row(Ui.Button(L.Get("Reprendre une photo"),Import,"folder")),FieldAndButton(L.Get("Dossier d’originaux de l’événement"),input,FolderButton(input)),
                Ui.Text(L.Get("Les captures en attente sont écartées à la fin de la session. Choisissez un dossier distinct des exports."),13,false,"Muted")));

            primaryModel=Ui.Select(new object[0]);
            UpdateModelChoices(primaryModel,settings.Model,false);
            string availableModel=settings.Model;
            bool rebuildingDefault=false;
            primaryModel.SelectionChanged+=(s,e)=>{
                var choice=primaryModel.SelectedItem as Model;
                if(!rebuildingDefault&&choice!=null)availableModel=choice.Id;
            };
            var savedModel=Ui.Text(settings.Model.Length==0?L.Get("Aucun modèle enregistré."):L.Format("Modèle enregistré : {0}",settings.Model),12,false,"Muted");
            var perStyle=Ui.Select(styles,styles[0]);
            var edit=Ui.Input();edit.TextWrapping=TextWrapping.Wrap;edit.AcceptsReturn=true;edit.MinHeight=186;
            edit.VerticalScrollBarVisibility=ScrollBarVisibility.Auto;
            styleModel=Ui.Select(new object[0]);
            var drafts=new Dictionary<string,string>(settings.Prompts);
            var variants=new Dictionary<string,string>(settings.Variants);
            bool updating=false;
            string styleOverride="";
            Action loadStyle=()=>{
                updating=true;
                var choice=(Style)perStyle.SelectedItem;string current;
                edit.Text=drafts.TryGetValue(choice.id,out current)?current:choice.prompt;
                styleOverride=variants.TryGetValue(choice.id,out current)?current:"";
                UpdateModelChoices(styleModel,styleOverride,true);
                updating=false;
            };
            perStyle.SelectionChanged+=(s,e)=>loadStyle();
            edit.TextChanged+=(s,e)=>{if(!updating)drafts[((Style)perStyle.SelectedItem).id]=edit.Text;};
            styleModel.SelectionChanged+=(s,e)=>{
                if(!updating&&styleModel.SelectedItem!=null){
                    styleOverride=((Model)styleModel.SelectedItem).Id;
                    variants[((Style)perStyle.SelectedItem).id]=styleOverride;
                }
            };
            loadStyle();

            comparisonSelection.Clear();comparisonOptions=new StackPanel();
            Action populateBenchmark=()=>{
                comparisonOptions.Children.Clear();comparisonSelection.Clear();
                if(models.Count==0)comparisonOptions.Children.Add(Ui.Text(L.Get("Actualisez le catalogue pour afficher les modèles."),13,false,"Muted"));
                foreach(var model in models){
                    var check=Ui.Check(model.Name);comparisonOptions.Children.Add(check);comparisonSelection.Add(Tuple.Create(model,check));
                }
            };
            populateBenchmark();
            populateAfterKeyChange=()=>{
                rebuildingDefault=true;
                try {UpdateModelChoices(primaryModel,availableModel,false);}
                finally {rebuildingDefault=false;}
                loadStyle();populateBenchmark();
            };
            Action refresh=async()=>{
                await Work(L.Get("Actualisation du catalogue…"),async()=>{
                    models=await Task.Run(()=>Router.Models(Local.Key));
                    populateAfterKeyChange();
                    Notify(L.Format("Modèles compatibles récupérés auprès d’OpenRouter : {0}.",models.Count));
                });
            };
            add("Modèles IA",Ui.Stack(savedModel,Ui.Field(L.Get("Modèle par défaut"),primaryModel),Ui.Row(Ui.Button(L.Get("Actualiser les modèles"),refresh,"repeat",true)),
                Ui.Text(L.Get("La liste affiche uniquement les modèles qui acceptent un portrait de référence et produisent une image. Actualisez-la après avoir enregistré la clé."),13,false,"Muted")));
            add("Styles et prompts",Ui.Stack(Ui.Field(L.Get("Style"),perStyle),Ui.Field(L.Get("Prompt en anglais"),edit),Ui.Field(L.Get("Modèle de ce style"),styleModel),
                Ui.Row(Ui.Button(L.Get("Rétablir le prompt"),()=>{drafts.Remove(((Style)perStyle.SelectedItem).id);loadStyle();}),Ui.Button(L.Get("Actualiser les modèles"),refresh,"repeat"))));

            var output=Ui.Input(settings.Output);
            var printerNames=new List<object> {L.Get("Sélectionner une imprimante")};
            try {printerNames.AddRange(BoothPrint.Printers());}catch(Exception){Notify(L.Get("Windows n’a pas pu lister les imprimantes."),true);}
            if(!string.IsNullOrEmpty(settings.Printer)&&!printerNames.Contains(settings.Printer))printerNames.Add(settings.Printer);
            var printer=Ui.Select(printerNames,settings.Printer);
            var paper=Ui.Select(new[]{"10x15","A4"},settings.Format);
            add("Impression",Ui.Stack(Ui.Field(L.Get("Imprimante Windows"),printer),Ui.Field(L.Get("Format par défaut"),paper),
                FieldAndButton(L.Get("Dossier d’exports"),output,FolderButton(output)),Ui.Text(L.Get("Les marges et le sans bordure sont définis par le pilote. FAMY lance un tirage uniquement après validation de l’aperçu."),13,false,"Muted")));

            var benchStyle=Ui.Select(styles,styles[0]);compareCards=new WrapPanel();
            var benchProgress=Progress();benchProgress.Visibility=Visibility.Collapsed;
            var benchRun=Ui.Button(L.Get("Lancer la comparaison"),async()=>{
                if(original==null){Notify(L.Get("Importez une photo avant la comparaison."),true);return;}
                if(settings.Simulation){Notify(L.Get("Désactivez et enregistrez la simulation avant une comparaison réelle."),true);return;}
                if(adult.Text.Trim()!=settings.AdultProvider||zdr.IsChecked!=settings.RequireZdr||simulation.IsChecked!=settings.Simulation) {
                    Notify(L.Get("Enregistrez les modifications OpenRouter avant la comparaison."),true);return;
                }
                var list=comparisonSelection.Where(option=>option.Item2.IsChecked==true).Select(option=>option.Item1).ToArray();
                if(list.Length<2||list.Length>4){Notify(L.Get("Sélectionnez deux à quatre modèles."),true);return;}
                bool requireZdr;
                string provider=AuthorizedProvider(out requireZdr);if(provider==null)return;
                benchProgress.Visibility=Visibility.Visible;
                try {await RunComparison(original,(Style)benchStyle.SelectedItem,list,provider,requireZdr:requireZdr);}
                finally {benchProgress.Visibility=Visibility.Collapsed;}
            },null,true);
            var checkScroller=Ui.Scroll(comparisonOptions);checkScroller.MaxHeight=185;
            add("Comparateur",Ui.Stack(Ui.Text(original==null?L.Get("Importez une photo depuis l’accueil pour lancer un essai."):original.Name,13,false,"Muted"),
                Ui.Field(L.Get("Style commun"),benchStyle),checkScroller,Ui.Text(L.Get("Deux à quatre générations peuvent être facturées."),13,false,"Muted"),Ui.Row(Ui.Button(L.Get("Actualiser les modèles"),refresh,"repeat"),benchRun),benchProgress));
            ((Panel)content["Comparateur"]).Children.Add(compareCards);
            historyRows=new StackPanel();
            add("Historique",historyRows);
            RefreshHistory();
            add("Historique",Ui.Row(Ui.Button(L.Get("Effacer l’historique"),async()=>{
                if(!Ui.Confirm(this,L.Get("Effacer l’historique ?"),L.Get("Cette action supprime les entrées de génération enregistrées sur ce poste."),L.Get("Effacer")))return;
                await Work(L.Get("Suppression de l’historique…"),async()=>{
                    await SaveHistory(true);RefreshHistory();Notify(L.Get("Historique effacé."));
                });
            })));
            var kiosk=Ui.Check(L.Get("Activer le mode kiosque"),settings.Kiosk);
            var pinField=new PasswordBox {MaxLength=12};
            var timeout=Ui.Input(settings.IdleSeconds.ToString());timeout.MaxLength=4;
            var duration=Ui.Input(settings.Retention.ToString());duration.MaxLength=3;
            add("Accès et données",Ui.Stack(kiosk,Ui.Field(settings.PinHash.Length==0?L.Get("Nouveau code opérateur"):L.Get("Remplacer le code opérateur"),pinField),
                Ui.Field(L.Get("Inactivité en kiosque (30 à 3 600 secondes)"),timeout),
                Ui.Field(L.Get("Conserver les copies pendant combien de jours ? (0–365)"),duration),
                Ui.Text(L.Get("0 arrête les copies et leur purge automatique. Les anciens fichiers sans préfixe FAMY-copy restent à examiner manuellement."),13,false,"Muted"),
                Ui.Row(Ui.Button(L.Get("Supprimer les copies gérées"),async()=>{
                    if(!Ui.Confirm(this,L.Get("Supprimer les copies gérées ?"),L.Get("Seules les images du stockage interne FAMY seront supprimées."),L.Get("Supprimer")))return;
                    await Work(L.Get("Suppression des copies…"),async()=>{await Task.Run(()=>Local.Purge(0,true));Notify(L.Get("Copies gérées supprimées."));});
                }))));
            selectSection=section=>{
                if(section!="OpenRouter")MaskDraft();
                viewer.Content=content[section];viewer.ScrollToTop();
                foreach(var item in menus)item.Value.Background=Ui.Tone(item.Key==section?"Accent":"Surface");
            };
            saveBox.Child=Ui.Row(Ui.Button(L.Get("Enregistrer les réglages"),async()=>{
                await Work(L.Get("Enregistrement des réglages…"),async()=>{
                    int keep,idleSeconds;
                    if(!int.TryParse(timeout.Text,out idleSeconds)||idleSeconds<30||idleSeconds>3600)
                        throw L.Known(new IOException(L.Get("Inactivité en kiosque (30 à 3 600 secondes)")));
                    if(!int.TryParse(duration.Text,out keep)||keep<0||keep>365)throw L.Known(new IOException(L.Get("La conservation doit être comprise entre 0 et 365 jours.")));
                    string inputValue=input.Text,outputValue=output.Text;
                    string inputFolder=await Task.Run(()=>VerifyDirectory(inputValue)),outputFolder=await Task.Run(()=>VerifyDirectory(outputValue));
                    if(inputFolder.Length>0&&outputFolder.Length>0&&(Local.Inside(inputFolder,outputFolder)||Local.Inside(outputFolder,inputFolder)))
                        throw L.Known(new IOException(L.Get("Choisissez des dossiers distincts pour les exports et les originaux LumaBooth.")));
                    string adultId=adult.Text.Trim();
                    if(adultId.Length==0&&simulation.IsChecked!=true)throw L.Known(new IOException(L.Get("Configurez le fournisseur dans les réglages opérateur.")));
                    if(adultId.Length>0&&!Local.ValidProvider(adultId))
                        throw L.Known(new IOException(L.Get("Saisissez un seul identifiant de fournisseur par champ, sans espaces.")));
                    if(kiosk.IsChecked==true&&printer.SelectedIndex>0&&BoothPrint.InteractiveQueue((string)printer.SelectedItem))
                        throw L.Known(new IOException(L.Get("Sélectionnez une imprimante physique pour le kiosque.")));
                    var next=new Settings {
                        Input=inputFolder,Output=outputFolder,AdultProvider=adultId,RequireZdr=zdr.IsChecked==true,IdleSeconds=idleSeconds,Simulation=simulation.IsChecked==true,
                        Format=(string)paper.SelectedItem,Printer=printer.SelectedIndex==0?"":(string)printer.SelectedItem,
                        Retention=keep,Model=availableModel,Kiosk=kiosk.IsChecked==true,PinHash=settings.PinHash,PinSalt=settings.PinSalt,
                        Prompts=new Dictionary<string,string>(drafts),Variants=new Dictionary<string,string>(variants)
                    };
                    string pin=pinField.Password;
                    if(pin.Length>0){
                        if(!Regex.IsMatch(pin,@"^[0-9]{6,12}$"))throw L.Known(new IOException(L.Get("Le code opérateur doit contenir 6 à 12 chiffres.")));
                        next.PinSalt=Local.Salt();next.PinHash=await Task.Run(()=>Local.HashPin(pin,next.PinSalt));
                    }
                    if(next.Kiosk&&next.PinHash.Length==0)throw L.Known(new IOException(L.Get("Définissez un code avant d’activer le kiosque.")));
                    await Task.Run(()=>Local.Write("settings.json",next));
                    if(next.Input!=settings.Input||next.Kiosk!=settings.Kiosk){ResetBoundary();watchState="";}
                    settings=next;ApplyKiosk();pinField.Clear();
                    savedModel.Text=settings.Model.Length==0?L.Get("Aucun modèle enregistré."):L.Format("Modèle enregistré : {0}",settings.Model);
                    try {await Task.Run(()=>Local.Purge(next.Retention,false));}
                    catch(IOException){Notify(L.Get("Réglages enregistrés.")+" "+L.Get("Certaines copies locales n’ont pas pu être purgées."),true);return;}
                    Notify(L.Get("Réglages enregistrés."));
                });
            },"save",true));
            selectSection("OpenRouter");
        }
    }
}
