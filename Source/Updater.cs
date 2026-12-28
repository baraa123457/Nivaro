using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Diagnostics;
using System.Threading;
using System.Security.Cryptography;
using System.Collections.Generic;
using System.Windows;

internal static class NivaroUpdate {
    internal static readonly string Image=Assembly.GetExecutingAssembly().Location;
    internal static readonly string Target=Path.GetDirectoryName(Image);
    internal static readonly string[] Runtime={"sing-box.exe","libcronet.dll","SNI.json","LICENSE","Readme.txt","Start.cmd","Nivaro.exe"};
    static readonly string[] Portable={"Check-Game.cmd","Test.cmd","Rebuild.ps1","Source/Activity.json","Source/Cdn.cs","Source/Manual.cs","Source/Navigation.cs","Source/Nivaro.ico","Source/Nivaro.png","Source/PairCode.cs","Source/Panel.cs","Source/Phone.json","Source/UI.xaml","Source/Updater.cs"};
    internal static IEnumerable<string> Managed(){
        return Runtime.Concat(File.Exists(Path.Combine(Target,"Rebuild.ps1"))?Portable:new string[0]);
    }
    internal static string Hash(string file){
        using(var stream=File.OpenRead(file))using(var sha=SHA256.Create())
            return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
    }
    internal static string Manifest(string stage,IEnumerable<string> files=null){
        using(var sha=SHA256.Create()){
            var entries=(files??Managed().Where(n=>File.Exists(Path.Combine(stage,n)))).OrderBy(n=>n,StringComparer.Ordinal).Select(n=>n+"="+Hash(Path.Combine(stage,n)));
            return BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.UTF8.GetBytes(string.Join("\n",entries)))).Replace("-","");
        }
    }
    internal static void Record(string message){
        try{
            var logs=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Nivaro");
            Directory.CreateDirectory(logs);
            File.AppendAllText(Path.Combine(logs,"update.log"),DateTime.Now.ToString("s")+" "+message+" | image="+Image+" | target="+Target+Environment.NewLine);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal static string EventName(string id){return "Local\\NivaroUpdate"+id;}
    internal static void Cleanup(string path){
        try{if(Directory.Exists(path))Directory.Delete(path,true);}
        catch(Exception e){Record("Temporary cleanup failed: "+e.Message);}
    }
#if UPDATER
    static void CheckPath(string path){
        if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)throw new IOException("Refusing linked update path: "+path);
    }
    static void Replace(string staged,string dest){
        for(int i=0;;i++){
            try{
                if(File.Exists(dest))File.Replace(staged,dest,null);
                else File.Move(staged,dest);
                return;
            }catch(IOException){if(i>=9)throw;Thread.Sleep(250);}
        }
    }
    static Process StartApp(string id){
        return Process.Start(new ProcessStartInfo(Path.Combine(Target,"Nivaro.exe"),id==null?"":"--updated "+id){
            UseShellExecute=false,WorkingDirectory=Target});
    }
    static void Apply(string dir,string digest,string id,Version version){
        string stage=Path.Combine(dir,"new"),backup=Path.Combine(dir,"backup");
        bool preserve=false;
        var changed=new List<string>();
        var app=Path.Combine(Target,"Nivaro.exe");
        try{
            CheckPath(dir);CheckPath(stage);
            if(Manifest(stage)!=digest)throw new InvalidDataException("The update changed after verification.");
            var names=Managed().Where(n=>File.Exists(Path.Combine(stage,n))).OrderBy(n=>n=="Nivaro.exe").ToArray();
            Directory.CreateDirectory(backup);
            foreach(string n in names){
                string dst=Path.Combine(Target,n),bak=Path.Combine(backup,n);
                if(n.StartsWith("Source/")){
                    CheckPath(Path.Combine(stage,"Source"));
                    Directory.CreateDirectory(Path.GetDirectoryName(dst));CheckPath(Path.GetDirectoryName(dst));
                }
                CheckPath(Path.Combine(stage,n));
                if(!File.Exists(dst))continue;
                CheckPath(dst);
                Directory.CreateDirectory(Path.GetDirectoryName(bak));
                File.Copy(dst,bak);
            }
            Record("Backup completed. Applying "+version);
            foreach(string n in names){
                var dst=Path.Combine(Target,n);
                var src=Path.Combine(stage,n);
                if(File.Exists(dst)&&Hash(src)==Hash(dst))continue;
                string hash=Hash(src);
                Replace(src,dst);
                changed.Add(n);
                if(hash!=Hash(dst))throw new IOException("Verification failed for "+n);
            }
            if(Manifest(Target,names)!=digest)
                throw new IOException("Incomplete installation.");
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,EventName(id)+"Ready"))
            using(var child=StartApp(id)){
                // Legacy versions predate the ready signal.
                bool legacy=version<new Version(0,8,40);
                var watch=Stopwatch.StartNew();
                while(!ready.WaitOne(150)){
                    if(child.HasExited)throw new IOException("The new version exited during startup.");
                    if(legacy && child.MainWindowHandle!=IntPtr.Zero && child.MainWindowTitle.Contains("Network control"))break;
                    if(watch.ElapsedMilliseconds>=45000){
                        if(!child.HasExited){child.Kill();child.WaitForExit(5000);}
                        throw new IOException("New version did not finish starting.");
                    }
                }
            }
            Record("Restart verified "+version);
        }catch(Exception e){
            var errors=new List<string>();
            changed.Reverse();
            foreach(string n in changed){
                try{
                    string dst=Path.Combine(Target,n),bak=Path.Combine(backup,n);
                    if(File.Exists(bak))Replace(bak,dst);else File.Delete(dst);
                }catch(Exception failure){errors.Add(failure.Message);}
            }
            preserve=errors.Count>0;
            string message="Update failed in "+Target+"\n"+e.Message;
            if(preserve)message+="\nRecovery files: "+backup+"\n"+string.Join("\n",errors);
            else{
                message+="\nPrevious version retained.";
                try{using(var old=StartApp(null)){}}
                catch(Exception restart){message+="\nPlease reopen "+app+". "+restart.Message;}
            }
            Record(message);
            MessageBox.Show(message,"Nivaro update");
        }finally{if(!preserve)Cleanup(dir);}
    }
    [STAThread] static int Main(string[] args){
        if(args.Length!=4)return 1;
        try{
            var id=Guid.ParseExact(args[1],"N").ToString("N");
            var version=Version.Parse(args[3]);
            using(var parent=Process.GetProcessById(int.Parse(args[0]))){
                if(!string.Equals(parent.MainModule.FileName,Path.Combine(Target,"Nivaro.exe"),StringComparison.OrdinalIgnoreCase))return 2;
                using(var started=EventWaitHandle.OpenExisting(EventName(id)))started.Set();
                if(!parent.WaitForExit(60000))throw new IOException("Nivaro is still running. No files replaced.");
            }
            Apply(Path.Combine(Target,".nivaro-"+id),args[2],id,version);
            return 0;
        }catch(Exception e){Record(e.Message);MessageBox.Show(e.Message,"Nivaro update");return 1;}
    }
#endif
}
