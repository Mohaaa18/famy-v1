using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Famy;
using Microsoft.Win32;

static class Setup {
    static string Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"FAMY AI");
    static string DataFolder { get {return Path.Combine(Home,"Data");} }
    static string AppFolder { get {return Path.Combine(Home,"Application");} }
    static string Shortcut {get {return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"FAMY AI.lnk");}}
    static string DesktopShortcut {
        get {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolderOption.DoNotVerify);
            return string.IsNullOrEmpty(desktop) ? null : Path.Combine(desktop, "FAMY AI.lnk");
        }
    }
    const string UninstallKey=@"Software\Microsoft\Windows\CurrentVersion\Uninstall\FamyAiBooth";
    [STAThread]
    static void Main(string[] args) {
        if(args.Length==2&&args[0]=="--extract") {
            try{Extract(args[1]);}catch{Environment.ExitCode=1;}
            return;
        }
        if(args.Length==2&&args[0]=="--verify-upgrade") {
            try{
                string home=Path.GetFullPath(args[1]);
                ReplaceApplication(home,Path.Combine(home,"Application"));
            }catch{Environment.ExitCode=1;}
            return;
        }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        L.Load(DataFolder);
        if(args.Length==1&&args[0]=="--uninstall"){Uninstall();return;}
        using(var icon=Icon.ExtractAssociatedIcon(Assembly.GetExecutingAssembly().Location))
        using(var form=new Form {Text=L.Get("Installer FAMY AI"),Icon=icon,ClientSize=new Size(500,240),StartPosition=FormStartPosition.CenterScreen,
            MaximizeBox=false,FormBorderStyle=FormBorderStyle.FixedDialog,BackColor=Color.FromArgb(21,24,26),ForeColor=Color.White,Font=new Font("Segoe UI",11)}) {
            var title=new Label {Text="FAMY AI",Location=new Point(24,22),AutoSize=true,Font=new Font("Segoe UI",24,FontStyle.Bold)};
            const string description="Installez le studio photo FAMY AI pour votre compte Windows. Des raccourcis seront ajoutés sur le Bureau et dans le menu Démarrer.";
            var copy=new Label {Text=L.Get(description),Location=new Point(26,83),Size=new Size(447,70)};
            var button=new Button {Text=L.Get("Installer"),Location=new Point(311,169),Size=new Size(160,45),BackColor=Color.FromArgb(217,235,174),ForeColor=Color.Black,FlatStyle=FlatStyle.Flat};
            var language=new ComboBox {DropDownStyle=ComboBoxStyle.DropDownList,Location=new Point(329,32),Width=142,AccessibleName=L.Get("Langue / Language")};
            language.Items.AddRange(new[]{"Français","English"});
            language.SelectedIndex=L.Language=="en"?1:0;
            language.SelectedIndexChanged+=(s,e)=>{
                string choice=language.SelectedIndex==1?"en":"fr";
                if(choice==L.Language)return;
                try {L.Save(DataFolder,choice);}
                catch(Exception error) {
                    if(!(error is IOException||error is UnauthorizedAccessException))throw;
                    language.SelectedIndex=L.Language=="en"?1:0;
                    MessageBox.Show(form,L.Get("Impossible d’enregistrer la langue choisie."),"FAMY AI",MessageBoxButtons.OK,MessageBoxIcon.Error);
                    return;
                }
                form.Text=L.Get("Installer FAMY AI");
                copy.Text=L.Get(description);
                button.Text=L.Get("Installer");
            };
            button.Click+=(s,e)=>{
                try {
                    Install();
                    if(Ask(form,L.Get("Installation terminée. Ouvrir FAMY AI ?")))
                        Process.Start(Path.Combine(AppFolder,"FAMY AI.exe"));
                    form.Close();
                } catch(Exception error){MessageBox.Show(form,L.Message(error,"L’installation a échoué."),L.Get("Installation FAMY AI"),MessageBoxButtons.OK,MessageBoxIcon.Error);}
            };
            form.Controls.AddRange(new Control[]{title,language,copy,button});form.AcceptButton=button;Application.Run(form);
        }
    }
    static bool Ask(IWin32Window owner,string message) {
        using(var dialog=new Form {Text="FAMY AI",ClientSize=new Size(470,135),MinimizeBox=false,MaximizeBox=false,
            ShowInTaskbar=false,FormBorderStyle=FormBorderStyle.FixedDialog,Font=new Font("Segoe UI",11),
            StartPosition=owner==null?FormStartPosition.CenterScreen:FormStartPosition.CenterParent}) {
            var text=new Label {Text=message,Location=new Point(20,18),Size=new Size(430,62)};
            var yes=new Button {Text=L.Get("Oui"),DialogResult=DialogResult.Yes,Location=new Point(254,85),Size=new Size(90,32)};
            var no=new Button {Text=L.Get("Non"),DialogResult=DialogResult.No,Location=new Point(358,85),Size=new Size(90,32)};
            dialog.Controls.AddRange(new Control[]{text,yes,no});
            dialog.AcceptButton=yes;dialog.CancelButton=no;
            return dialog.ShowDialog(owner)==DialogResult.Yes;
        }
    }
    static void Extract(string target) {
        Directory.CreateDirectory(target);
        string prefix=Path.GetFullPath(target).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload"))
        using(var zip=new ZipArchive(source,ZipArchiveMode.Read)) {
            foreach(var entry in zip.Entries) {
                if(entry.Name.Length==0)continue;
                string path=Path.GetFullPath(Path.Combine(prefix,entry.FullName));
                if(!path.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))throw L.Known(new IOException(L.Get("Archive invalide.")));
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                entry.ExtractToFile(path,false);
            }
        }
    }
    static void CheckApplication(string folder) {
        var owned=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using(var source=Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload"))
        using(var zip=new ZipArchive(source,ZipArchiveMode.Read))
            foreach(var entry in zip.Entries)owned.Add(entry.FullName.Replace('/','\\'));
        CheckContents(folder,"",owned);
    }
    static void CheckContents(string path,string prefix,HashSet<string> owned) {
        const string message="Le dossier Application contient des éléments inconnus ou liés. Conservez vos fichiers personnels séparément avant de continuer.";
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw L.Known(new IOException(L.Get(message)));
        foreach(var file in new DirectoryInfo(path).EnumerateFileSystemInfos()) {
            if((file.Attributes&FileAttributes.ReparsePoint)!=0)throw L.Known(new IOException(L.Get(message)));
            if(file is DirectoryInfo&&prefix==""&&file.Name=="illustrations")
                CheckContents(file.FullName,"illustrations\\",owned);
            else if(file is DirectoryInfo||!owned.Contains(prefix+file.Name))throw L.Known(new IOException(L.Get(message)));
        }
    }
    static void ReplaceApplication(string home,string folder) {
        Directory.CreateDirectory(home);
        string staged=Path.Combine(home,"Setup-"+Guid.NewGuid().ToString("N"));
        string backup=staged+"-previous";
        try {
            Extract(staged);
            if(Directory.Exists(folder)){CheckApplication(folder);Directory.Move(folder,backup);}
            try{Directory.Move(staged,folder);}
            catch{if(Directory.Exists(backup))Directory.Move(backup,folder);throw;}
        }finally{if(Directory.Exists(staged))Directory.Delete(staged,true);}
        if(Directory.Exists(backup))Directory.Delete(backup,true);
    }
    static void Install() {
        if(Process.GetProcessesByName("FAMY AI").Length>0)throw L.Known(new IOException(L.Get("Fermez FAMY AI avant de l’installer.")));
        string desktopShortcut = DesktopShortcut;
        if (desktopShortcut == null) throw L.Known(new IOException(L.Get("Le dossier Bureau de ce compte Windows est introuvable.")));
        Directory.CreateDirectory(Path.GetDirectoryName(desktopShortcut));
        ReplaceApplication(Home,AppFolder);
        string self=Assembly.GetExecutingAssembly().Location;
        string uninstall=Path.Combine(Home,"FAMY AI Uninstall.exe");
        File.Copy(self,uninstall,true);
        Type type=Type.GetTypeFromProgID("WScript.Shell");
        object shell=Activator.CreateInstance(type);
        try {
            CreateShortcut(shell, Shortcut);
            CreateShortcut(shell, desktopShortcut);
        } finally {
            Marshal.FinalReleaseComObject(shell);
        }
        using(var key=Registry.CurrentUser.CreateSubKey(UninstallKey)){
            key.SetValue("DisplayName","FAMY AI");key.SetValue("DisplayVersion",Assembly.GetExecutingAssembly().GetName().Version.ToString(3));
            key.SetValue("Publisher","FAMY");key.SetValue("InstallLocation",AppFolder);
            key.SetValue("DisplayIcon",Path.Combine(AppFolder,"FAMY AI.exe"));
            key.SetValue("UninstallString","\""+uninstall+"\" --uninstall");
            key.SetValue("NoModify",1);key.SetValue("NoRepair",1);
        }
    }
    static void CreateShortcut(object shell, string path) {
        dynamic link = ((dynamic)shell).CreateShortcut(path);
        try {
            string executable = Path.Combine(AppFolder, "FAMY AI.exe");
            link.TargetPath = executable;
            link.IconLocation = executable+",0";
            link.WorkingDirectory = AppFolder;
            link.Description = L.Get("Studio photo FAMY AI");
            link.Save();
        } finally {
            Marshal.FinalReleaseComObject(link);
        }
    }
    static void Uninstall() {
        if(!Ask(null,L.Get("Désinstaller FAMY AI ? Vos paramètres et photos locales seront conservés.")))return;
        try{
            if(Process.GetProcessesByName("FAMY AI").Length>0)throw L.Known(new IOException(L.Get("Fermez FAMY AI avant de le désinstaller.")));
            if(Directory.Exists(AppFolder)){CheckApplication(AppFolder);Directory.Delete(AppFolder,true);}
            File.Delete(Shortcut);
            string desktopShortcut = DesktopShortcut;
            if (File.Exists(desktopShortcut)) File.Delete(desktopShortcut);
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey,false);
            string uninstall=Path.Combine(Home,"FAMY AI Uninstall.exe");
            MoveFileEx(uninstall,null,4);
            MessageBox.Show(L.Get("FAMY AI a été désinstallé."),"FAMY AI");
        }catch(Exception error){MessageBox.Show(L.Message(error,"La désinstallation a échoué."),"FAMY AI");}
    }
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool MoveFileEx(string existing,string replacement,int flags);
}
