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


class Setup {
    static bool machine;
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
    static System.Collections.Generic.List<Process> Running(string target){
        var match=new System.Collections.Generic.List<Process>();
        foreach(var p in Process.GetProcessesByName("Nivaro")){
            if(p.SessionId!=Process.GetCurrentProcess().SessionId)continue;
            if(Matches(p,target))match.Add(p);
        }
        match.Sort((a,b)=>a.MainWindowTitle.Contains("Network control").CompareTo(b.MainWindowTitle.Contains("Network control")));
        return match;
    }
    static bool CloseApp(Process p,string file){
        if(p.HasExited)return true;
        if(!Matches(p,file)||!String.Equals(Path.GetFileName(file),"Nivaro.exe",StringComparison.OrdinalIgnoreCase))return false;
        return p.CloseMainWindow()&&p.WaitForExit(20000);
    }
    static bool SettingsOnly(string dir){
        foreach(var file in Directory.GetFileSystemEntries(dir)){
            var name=Path.GetFileName(file);
            if(name!="LastSNI.txt"&&name!="Nivaro.Update.exe")return false;
        }
        return true;
    }
    static bool Matches(Process running,string target){
        string image=Image(running);
        if(String.Equals(image,target,StringComparison.OrdinalIgnoreCase))return true;
        return String.Equals(Path.GetDirectoryName(image),Path.Combine(Path.GetPathRoot(target),"Config.Msi"),StringComparison.OrdinalIgnoreCase)
            && String.Equals(Path.GetExtension(image),".rbf",StringComparison.OrdinalIgnoreCase)
            && running.MainWindowTitle.Contains("Network control") && File.Exists(target);
    }
    static void Extract(string file){
        using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream(machine?"machine":"package"))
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
    [STAThread] static int Main(string[] args){
        try{
            if(args.Length!=2 || (args[0]!="AllUsers" && args[0]!="CurrentUser"))return 2;
            machine=args[0]=="AllUsers";
            string path=Path.GetFullPath(args[1]).TrimEnd('\\');
            if(path.Length<4||path.Length>220||path[1]!=':'||path.IndexOf(@"\Config.Msi\",StringComparison.OrdinalIgnoreCase)>=0||
               path.EndsWith(@"\Config.Msi",StringComparison.OrdinalIgnoreCase)||path.Contains("\"")||
               (path+"\\").StartsWith(Path.GetTempPath(),StringComparison.OrdinalIgnoreCase))
                throw new Exception("Choose a permanent local installation folder.");
            var reg=machine?Registry.LocalMachine:Registry.CurrentUser;
            using(var key=reg.OpenSubKey(@"Software\Nivaro")){
                var saved=key==null?null:key.GetValue("InstallPath") as string;
                if(!String.IsNullOrEmpty(saved)&&!String.Equals(saved.TrimEnd('\\'),path,StringComparison.OrdinalIgnoreCase))
                    throw new Exception("The registered installation folder has changed. Reopen Setup.");
            }
            var target=Path.Combine(path,"Nivaro.exe");
            if(Directory.Exists(path)&&!File.Exists(target)&&!SettingsOnly(path))
                throw new Exception("Choose an empty folder or the existing Nivaro installation.");
            if(File.Exists(target)&&new Version(FileVersionInfo.GetVersionInfo(target).FileVersion)>Assembly.GetExecutingAssembly().GetName().Version)
                throw new Exception("A newer version is already installed.");
            var running=Running(target);
            if(running.Count>0){

                if(MessageBox.Show("Close Nivaro to update? PC and phone connections will be interrupted.","Nivaro Setup",MessageBoxButtons.OKCancel)!=DialogResult.OK)return 3;
                foreach(var instance in running) if(!CloseApp(instance,target))throw new Exception("Nivaro did not close. Exit it and retry.");
                if(Running(target).Count>0)throw new Exception("Nivaro restarted. Close it and retry.");
            }
            Install(path);
            return 0;
        }catch(Exception e){MessageBox.Show(e.Message,"Nivaro Setup",MessageBoxButtons.OK,MessageBoxIcon.Error);return 1;}
    }
}

