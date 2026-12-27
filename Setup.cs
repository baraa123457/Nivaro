using System;
using System.IO;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.Win32;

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
        Place(hint,"Close Nivaro before installing. Your saved profiles stay in place.",26,152,506,60);
        Place(launch,"Launch Nivaro after setup",26,230,315,36);launch.Checked=true;
        Place(next,"Install",396,226,136,40);
        AcceptButton=next;
        browse.Click+=delegate{
            using(var d=new FolderBrowserDialog{Description="Choose the installation folder for Nivaro",SelectedPath=folder.Text}){
                if(d.ShowDialog(this)==DialogResult.OK)
                    folder.Text=String.Equals(Path.GetFileName(d.SelectedPath),"Nivaro",StringComparison.OrdinalIgnoreCase)?d.SelectedPath:Path.Combine(d.SelectedPath,"Nivaro");
            }
        };
        FormClosing+=delegate(object sender,FormClosingEventArgs e){e.Cancel=working;};
        next.Click+=async delegate{
            try{
                if(complete){
                    if(launch.Checked)Process.Start(new ProcessStartInfo(target){WorkingDirectory=Path.GetDirectoryName(target),UseShellExecute=true});
                    Close();return;
                }
                if(Process.GetProcessesByName("Nivaro").Length>0)throw new Exception("Exit Nivaro first, then click Install again.");
                string path=folder.Text.Trim();
                if(path.Length<4 || path[1]!=':' || path[2]!='\\' || path.Contains("\""))throw new Exception("Choose a local folder, for example D:\\Apps\\Nivaro.");
                path=Path.GetFullPath(path).TrimEnd('\\');
                if(path.Length<4 || path.Length>220)throw new Exception("Choose a shorter folder path below a drive root.");
                target=Path.Combine(path,"Nivaro.exe");
                if(Directory.Exists(path) && Directory.GetFileSystemEntries(path).Length>0 && !File.Exists(target))
                    throw new Exception("Please choose an empty folder or your existing Nivaro folder.");
                folder.Text=path;working=true;folder.ReadOnly=true;browse.Enabled=next.Enabled=false;
                hint.Text="Installing Nivaro…";
                await Task.Run(()=>Install(path));
                if(!File.Exists(target))throw new Exception("Windows Installer did not put Nivaro here. Check your existing installation.");
                complete=true;next.Text="Finish";hint.Text="Installation complete. Click Finish to continue.";
            }catch(Exception ex){hint.Text=ex.Message;}
            finally{working=false;next.Enabled=true;browse.Enabled=!complete;folder.ReadOnly=complete;}
        };
    }
    static void Extract(string file){
        using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("package"))
        using(var output=new FileStream(file,FileMode.CreateNew,FileAccess.Write))input.CopyTo(output);
    }
    static void Install(string path){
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
    [STAThread] static void Main(){
        Application.EnableVisualStyles();Application.Run(new Setup());
    }
}
