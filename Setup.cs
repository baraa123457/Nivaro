using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Win32;
using System.Runtime.InteropServices;
using System.Text;
using System.Security.Principal;


class Setup : Form {
    TextBox folder=new TextBox();
    Button browse=new Button(), next=new Button();
    CheckBox launch=new CheckBox();
    Label hint=new Label();
    bool complete,working;
    string target;
    T Place<T>(T c,string title,int x,int y,int width,int height) where T:Control {
        c.Text=title;c.SetBounds(x,y,width,height);Controls.Add(c);
        if(c is Button){
            var b=(Button)(Control)c;b.FlatStyle=FlatStyle.Flat;b.FlatAppearance.BorderSize=0;
            b.BackColor=Color.FromArgb(101,224,189);b.ForeColor=BackColor;
        }
        return c;
    }
    [DllImport("kernel32.dll")] static extern IntPtr OpenProcess(int access,bool inherit,int id);
    [DllImport("kernel32.dll",CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process,int flags,StringBuilder name,ref int length);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
    static string Image(Process proc){
        var handle=OpenProcess(0x1000,false,proc.Id);
        try{
            int length=32768;var value=new StringBuilder(length);
            if(handle==IntPtr.Zero||!QueryFullProcessImageName(handle,0,value,ref length))
                throw new Exception("Cannot identify the running Nivaro. Try running Setup as administrator.");
            return value.ToString();
        }finally{if(handle!=IntPtr.Zero)CloseHandle(handle);}
    }
    static Process Running(){
        Process match=null;
        foreach(var p in Process.GetProcessesByName("Nivaro")){
            if(p.SessionId!=Process.GetCurrentProcess().SessionId)continue;
            if(match!=null)throw new Exception("Multiple copies are running. Close the other copies and retry.");
            match=p;
        }
        return match;
    }
    static bool CloseApp(Process p,string file){
        if(Process.GetProcessesByName("Nivaro").Length==0)return true;
        if(!String.Equals(Image(p),file,StringComparison.OrdinalIgnoreCase)||!String.Equals(Path.GetFileName(file),"Nivaro.exe",StringComparison.OrdinalIgnoreCase))return false;
        return p.CloseMainWindow()&&p.WaitForExit(20000);
    }
    static void Shutdown(Process p,string file){
        try{if(CloseApp(p,file))return;}catch(System.ComponentModel.Win32Exception){}
        if(!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)){
            using(var helper=Process.Start(new ProcessStartInfo(Application.ExecutablePath,"--close "+p.Id+" \""+file+"\""){UseShellExecute=true,Verb="runas"})){
                helper.WaitForExit();if(helper.ExitCode==0)return;
            }
        }
        throw new Exception("Nivaro did not close. Update cancelled. No files replaced.");
    }
    static bool SettingsOnly(string dir){
        return Directory.Exists(dir)&&File.Exists(Path.Combine(dir,"LastSNI.txt"))&&Directory.GetFileSystemEntries(dir).Length==1;
    }
    static string LegacyFolder(string dir){
        var parent=Path.GetDirectoryName(dir);
        if(!Directory.Exists(parent))return dir;
        Version best=null;
        string selected=dir;
        foreach(string candidate in Directory.GetDirectories(parent,"Nivaro-*")){
            Version v;
            string file=Path.Combine(candidate,"Nivaro.exe");
            if(!Version.TryParse(Path.GetFileName(candidate).Substring("Nivaro-".Length),out v)||!File.Exists(file))continue;
            if(best==null||v>best){best=v;selected=candidate;}
        }
        return selected;
    }
    Setup(){
        Text="Nivaro Setup";Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath);
        Font=new Font("Segoe UI",10);ClientSize=new Size(560,296);
        BackColor=Color.FromArgb(12,19,31);ForeColor=Color.White;
        StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedDialog;MaximizeBox=false;
        Place(new Label(),"Nivaro   /   Setup",24,20,500,45).Font=new Font("Segoe UI",18,FontStyle.Bold);
        Place(new Label(),"Installation folder",26,78,470,24);
        var dir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Programs","Nivaro");
        Place(folder,dir,28,108,395,30);
        Place(browse,"Browse…",434,104,98,34);
        Place(hint,"Your saved profiles stay in place.",26,152,506,60);
        Place(launch,"Launch Nivaro after setup",26,230,315,36);launch.Checked=true;
        Place(next,"Install",396,226,136,40);
        AcceptButton=next;
        try{
            var active=Running();
            string saved=Registry.GetValue(@"HKEY_CURRENT_USER\Software\Nivaro","InstallPath",null) as string;
            if(active!=null)folder.Text=Path.GetDirectoryName(Image(active));
            else if(saved!=null&&File.Exists(Path.Combine(saved,"Nivaro.exe")))folder.Text=saved;
            else if(!File.Exists(Path.Combine(dir,"Nivaro.exe")))folder.Text=LegacyFolder(dir);
            if(File.Exists(Path.Combine(folder.Text,"Nivaro.exe"))){
                next.Text="Update";folder.ReadOnly=true;browse.Enabled=false;
                hint.Text=active!=null?"Update closes Nivaro and briefly disconnects PC and phones. Your profiles are kept.":"Update in this folder. Your profiles are kept.";
            }
        }catch(Exception e){hint.Text=e.Message;}
        browse.Click+=delegate{
            using(var d=new FolderBrowserDialog{Description="Choose the installation folder for Nivaro",SelectedPath=folder.Text}){
                if(d.ShowDialog(this)==DialogResult.OK)
                    folder.Text=File.Exists(Path.Combine(d.SelectedPath,"Nivaro.exe"))||String.Equals(Path.GetFileName(d.SelectedPath),"Nivaro",StringComparison.OrdinalIgnoreCase)?d.SelectedPath:Path.Combine(d.SelectedPath,"Nivaro");
            }
        };
        FormClosing+=delegate(object sender,FormClosingEventArgs e){e.Cancel=working;};
        next.Click+=async delegate{
            try{
                if(complete){
                    if(launch.Checked)Process.Start(new ProcessStartInfo(target){WorkingDirectory=Path.GetDirectoryName(target),UseShellExecute=true});
                    Close();return;
                }
                var running=Running();
                if(running!=null)folder.Text=Path.GetDirectoryName(Image(running));
                string path=folder.Text.Trim();
                if(path.Length<4 || path[1]!=':' || path[2]!='\\' || path.Contains("\""))throw new Exception("Choose a local folder, for example D:\\Apps\\Nivaro.");
                path=Path.GetFullPath(path).TrimEnd('\\');
                if(path.Length<4 || path.Length>220)throw new Exception("Choose a shorter folder path below a drive root.");
                target=Path.Combine(path,"Nivaro.exe");
                if(Directory.Exists(path) && Directory.GetFileSystemEntries(path).Length>0 && !File.Exists(target) && !SettingsOnly(path))
                    throw new Exception("Please choose an empty folder or your existing Nivaro folder.");
                if(running!=null&&!String.Equals(Image(running),target,StringComparison.OrdinalIgnoreCase))
                    throw new Exception("The running folder changed. Reopen Setup to update the active copy.");
                bool update=File.Exists(target);
                if(update){
                    if(new Version(FileVersionInfo.GetVersionInfo(target).FileVersion)>new Version(Assembly.GetExecutingAssembly().GetName().Version.ToString()))throw new Exception("A newer version is already installed.");
                    using(var probe=new FileStream(Path.Combine(path,Guid.NewGuid().ToString("N")),FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose)){}
                }
                if(running!=null && MessageBox.Show(this,"Close Nivaro and update in this folder?\n"+path+"\nPC and phone connections will be interrupted.","Update Nivaro",MessageBoxButtons.OKCancel)!=DialogResult.OK)return;
                folder.Text=path;working=true;folder.ReadOnly=true;browse.Enabled=next.Enabled=false;
                if(running!=null){
                    hint.Text="Closing Nivaro…";
                    await Task.Run(()=>Shutdown(running,target));
                }
                hint.Text=update?"Updating Nivaro…":"Installing Nivaro…";
                await Task.Run(()=>Install(path));
                if(!File.Exists(target)||FileVersionInfo.GetVersionInfo(target).FileVersion!=Assembly.GetExecutingAssembly().GetName().Version.ToString())throw new Exception("Windows Installer did not put Nivaro here. Check your existing installation.");
                string oldSetting=Path.Combine(dir,"LastSNI.txt"),newSetting=Path.Combine(path,"LastSNI.txt");
                if(SettingsOnly(dir)&&!File.Exists(newSetting)&&String.Equals(Path.GetDirectoryName(path),Path.GetDirectoryName(dir),StringComparison.OrdinalIgnoreCase)&&Path.GetFileName(path).StartsWith("Nivaro-",StringComparison.OrdinalIgnoreCase))
                    File.Copy(oldSetting,newSetting,false);
                complete=true;
                if(update&&launch.Checked){
                    Process.Start(new ProcessStartInfo(target){WorkingDirectory=path,UseShellExecute=true});
                    working=false;Close();return;
                }
                next.Text="Finish";hint.Text="Installation complete. Click Finish to continue.";
            }catch(Exception ex){hint.Text=ex.Message;}
            finally{working=false;next.Enabled=true;browse.Enabled=!complete&&next.Text!="Update";folder.ReadOnly=!browse.Enabled;}
        };
    }
    static void Extract(string file){
        using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("package"))
        using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write))input.CopyTo(output);
    }
    static void Install(string path){
        string app=Path.Combine(path,"Nivaro.exe");
        string backup=path+".backup-"+Guid.NewGuid().ToString("N");
        var saved=new System.Collections.Generic.List<string>();
        try{
            if(File.Exists(app)){
                Directory.CreateDirectory(backup);
                foreach(string file in new[]{"Nivaro.exe","sing-box.exe","libcronet.dll","SNI.json","Readme.txt","Start.cmd","LICENSE"}){
                    string from=Path.Combine(path,file);
                    if(!File.Exists(from))continue;
                    using(var check=new FileStream(from,FileMode.Open,FileAccess.Read,FileShare.None)){}
                    File.Move(from,Path.Combine(backup,file+".bak"));
                    saved.Add(file);
                }
            }
            RunMsi(path);
            if(!File.Exists(app)||FileVersionInfo.GetVersionInfo(app).FileVersion!=Assembly.GetExecutingAssembly().GetName().Version.ToString())throw new Exception("Installed version check failed in "+path);
        }catch(Exception cause){
            var failed=false;
            foreach(string file in saved){
                try{
                    Directory.CreateDirectory(path);
                    string from=Path.Combine(backup,file+".bak"),dest=Path.Combine(path,file);
                    if(File.Exists(dest))File.Replace(from,dest,null);else File.Move(from,dest);
                }catch{failed=true;}
            }
            if(failed)throw new Exception("Restore incomplete. Backup: "+backup,cause);
            try{Directory.Delete(backup);}catch{}
            throw;
        }
        try{
            foreach(string file in saved)File.Delete(Path.Combine(backup,file+".bak"));
            Directory.Delete(backup);
        }catch{}
    }
    static void RunMsi(string path){
        var temp=Path.Combine(Path.GetTempPath(),"Nivaro-"+Guid.NewGuid().ToString("N")+".msi");
        var log=Path.ChangeExtension(temp,"log");
        try{
            Extract(temp);
            var args="/i \""+temp+"\" /qn /norestart INSTALLDIR=\""+path+"\" /L*v \""+log+"\"";
            using(var p=Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"msiexec.exe"),args){UseShellExecute=false})){
                p.WaitForExit();
                if(p.ExitCode!=0 && p.ExitCode!=3010)throw new Exception("Installation failed ("+p.ExitCode+"). Log at "+log);
            }
        }finally{try{File.Delete(temp);}catch(IOException){}}
    }
    [STAThread] static void Main(string[] args){
        if(args.Length==3&&args[0]=="--close"){
            Environment.ExitCode=1;
            try{var proc=Running();if(proc==null||(proc.Id==int.Parse(args[1])&&CloseApp(proc,args[2])))Environment.ExitCode=0;}catch{}
            return;
        }
        Application.EnableVisualStyles();Application.Run(new Setup());
    }
}

