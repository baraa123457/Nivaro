using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Diagnostics;
using System.Reflection;
using System.Threading.Tasks;
using System.Security.Principal;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Threading;
using System.Runtime.InteropServices;

[assembly: AssemblyVersion("0.8.55.0")]
[assembly: AssemblyInformationalVersion("0.8.55")]
[assembly: AssemblyFileVersion("0.8.55.0")]
partial class PanelApp {
 [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
 static void ThemeTitle(Window target){
 target.SourceInitialized+=delegate{
 if(SystemParameters.HighContrast)return;
 var hwnd=new System.Windows.Interop.WindowInteropHelper(target).Handle;
 int dark=1,navy=0x1F130C,ink=0xFFF7F3,edge=0x473417;
 if(DwmSetWindowAttribute(hwnd,20,ref dark,4)!=0)DwmSetWindowAttribute(hwnd,19,ref dark,4);
 int borderResult=DwmSetWindowAttribute(hwnd,34,ref edge,4);
 int titleResult=DwmSetWindowAttribute(hwnd,35,ref navy,4);
 int textResult=DwmSetWindowAttribute(hwnd,36,ref ink,4);
 if(selftest&&(borderResult!=0||titleResult!=0||textResult!=0))throw new Exception("Windows title bar color request failed.");
 };
 }

 static readonly Version Release=new Version(0,8,55);
 sealed class PendingUpdate{
     public string Id,Folder,Digest;
     public Version Version;
 }
 static PendingUpdate ExtractUpdate(string zip,Version current,Version expected=null){
 using(var ar=System.IO.Compression.ZipFile.OpenRead(zip)){
 if(ar.Entries.Count>200)throw new Exception("Unexpected archive size.");
 var names=new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
 var files=new System.Collections.Generic.Dictionary<string,System.IO.Compression.ZipArchiveEntry>();
 Version version=null;long total=0;
 foreach(var item in ar.Entries){
 var name=item.FullName.Replace('\\','/');
 var m=Regex.Match(name,@"\ANivaro-([0-9]{1,5}\.[0-9]{1,5}\.[0-9]{1,5})/((?:Source/)?[A-Za-z0-9_-]+\.[A-Za-z0-9]+|LICENSE|Source/|)\z");
 if(!m.Success)throw new Exception("Choose an original Nivaro release ZIP with its versioned folder.");
 Version n=Version.Parse(m.Groups[1].Value);
 if(version!=null&&version!=n)throw new Exception("Multiple versions in this archive.");version=n;
 string rel=m.Groups[2].Value;
 if(rel==""||rel=="Source/")continue;
 if(Regex.IsMatch(Path.GetFileNameWithoutExtension(rel),@"^(CON|PRN|NUL|AUX|COM\d|LPT\d)$",RegexOptions.IgnoreCase)||!names.Add(rel))throw new Exception("Invalid file name.");
 if(item.Length>150000000||(total+=item.Length)>250000000)throw new Exception("Update exceeds the size limit.");
 files.Add(rel,item);}
 foreach(var name in new[]{"Nivaro.exe","sing-box.exe","libcronet.dll","SNI.json","LICENSE"})if(!files.ContainsKey(name)||files[name].Length==0)throw new Exception("Incomplete Nivaro release.");
 if(expected!=null&&version!=expected)throw new Exception("Release tag mismatch.");if(version<=current)throw new Exception("This package is version "+version+". Choose a version newer than "+current+".");
 var id=Guid.NewGuid().ToString("N");
 var folder=Path.Combine(NivaroUpdate.Target,".nivaro-"+id);
 var stage=Path.Combine(folder,"new");
 NivaroUpdate.Record("Preparing "+version);
 try{
 Directory.CreateDirectory(stage);
 var allowed=new System.Collections.Generic.HashSet<string>(NivaroUpdate.Managed(),StringComparer.OrdinalIgnoreCase);
 foreach(var file in files){
 if(!allowed.Contains(file.Key))continue;
 string target=Path.Combine(stage,file.Key);
 Directory.CreateDirectory(Path.GetDirectoryName(target));
 using(var stream=file.Value.Open())using(var dest=new FileStream(target,FileMode.CreateNew,FileAccess.Write)){
 byte[] buf=new byte[65536];int read;long done=0;
 while((read=stream.Read(buf,0,buf.Length))>0){done+=read;if(done>file.Value.Length)throw new Exception("Invalid file length.");dest.Write(buf,0,read);}
 if(done!=file.Value.Length)throw new Exception("Truncated archive.");}}
 var meta=FileVersionInfo.GetVersionInfo(Path.Combine(stage,"Nivaro.exe"));if(new Version(meta.FileMajorPart,meta.FileMinorPart,meta.FileBuildPart)!=version)throw new Exception("Application version does not match the ZIP.");
 return new PendingUpdate{Id=id,Folder=folder,Digest=NivaroUpdate.Manifest(stage),Version=version};
 }catch(Exception e){
 NivaroUpdate.Cleanup(folder);
 if(e is UnauthorizedAccessException || e is IOException)throw new IOException("Cannot stage update in "+NivaroUpdate.Target+". Check write permissions and free space. "+e.Message,e);
 throw;
 }
 }}
 PendingUpdate ready;
 bool closing,handedOff;
 void Offer(PendingUpdate update){
     if(closing){NivaroUpdate.Cleanup(update.Folder);return;}
     if(ready!=null)NivaroUpdate.Cleanup(ready.Folder);
     ready=update;
     restartButton.Content="Restart & update to v"+update.Version;
     restartButton.Visibility=Visibility.Visible;
     ShowStatus("Verified. Restarting will stop the PC and phone connections.");
 }
 void ApplyReady(){
     if(ready==null||closing||!checkRelease.IsEnabled)return;
     try{
         var helper=Path.Combine(NivaroUpdate.Target,"Nivaro.Update.exe");
         var temp=Path.Combine(ready.Folder,"worker.tmp");
         using(var input=Resource("worker"))
         using(var output=new FileStream(temp,FileMode.CreateNew,FileAccess.Write))input.CopyTo(output);
         if(File.Exists(helper))File.Replace(temp,helper,null);else File.Move(temp,helper);
         using(var started=new System.Threading.EventWaitHandle(false,System.Threading.EventResetMode.ManualReset,NivaroUpdate.EventName(ready.Id))){
             string args=Process.GetCurrentProcess().Id+" "+ready.Id+" "+ready.Digest+" "+ready.Version;
             using(var worker=Process.Start(new ProcessStartInfo(helper,args){WorkingDirectory=NivaroUpdate.Target,UseShellExecute=false})){
                 if(!started.WaitOne(10000))throw new IOException("Updater did not start. No application files were replaced.");
             }
         }
         handedOff=true;
         w.Close();
     }catch(Exception ex){
         NivaroUpdate.Record("Handoff failed: "+ex.Message);
         MessageBox.Show(w,"Cannot update "+NivaroUpdate.Target+". Check write permissions. "+ex.Message,"Nivaro update");
     }
 }
 const string Api="https://api.github.com/repos/baraa123457/Nivaro/releases/";

 class Asset {public string name {get;set;} public long id {get;set;} public string digest {get;set;} public long size {get;set;} }
 class Latest {public bool draft {get;set;} public bool prerelease {get;set;} public string tag_name {get;set;} public Asset[] assets {get;set;} }
 static HttpWebResponse Request(string endpoint,bool binary,bool web=false,bool head=false){
 var url=web?new Uri(WebReleases+endpoint):new Uri(endpoint.StartsWith("?")?Api.TrimEnd('/')+endpoint:Api+endpoint);
 for(int i=0;i<4;i++){
 var req=(HttpWebRequest)WebRequest.Create(url);
 if(head)req.Method="HEAD";
 req.AllowAutoRedirect=false;req.UserAgent="Nivaro/"+Release;req.Timeout=25000;req.ReadWriteTimeout=30000;
 req.Accept=web?"*/*":binary?"application/octet-stream":"application/vnd.github+json";

 var res=(HttpWebResponse)req.GetResponse();
 if(res.StatusCode==HttpStatusCode.OK)return res;
 using(res){
 Uri next;
 if(!binary||(int)res.StatusCode<300||(int)res.StatusCode>=400||!Uri.TryCreate(res.Headers["Location"],UriKind.Absolute,out next)||next.Scheme!="https"||!next.IsDefaultPort||!next.Host.EndsWith(".githubusercontent.com",StringComparison.OrdinalIgnoreCase))throw new Exception("Unexpected GitHub redirect.");
 url=next;}
 }throw new Exception("Too many redirects.");
 }
 static Asset SelectAsset(string json,Version current,out Version v){
 var data=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<Latest>(json);
 if(!Regex.IsMatch(data.tag_name??"",@"\Av\d{1,5}\.\d{1,5}\.\d{1,5}\z"))throw new Exception("Unexpected GitHub release tag.");
 v=Version.Parse(data.tag_name.Substring(1));
 if(v<=current)return null;
 string name="Nivaro-"+v+".zip";
 var a=data.assets.SingleOrDefault(x=>x.name==name);
 if(a==null)throw new Exception("The latest release has no "+name+" Windows package.");
 if(a.id<=0||a.size<=0||a.size>150000000||!Regex.IsMatch(a.digest??"",@"\Asha256:[0-9a-f]{64}\z"))throw new Exception("Missing checksum or invalid asset size.");
 return a;
 }
 static void Verify(Stream file,Asset a){
 file.Position=0;using(var hash=SHA256.Create()){
 if(file.Length!=a.size||"sha256:"+BitConverter.ToString(hash.ComputeHash(file)).Replace("-","").ToLowerInvariant()!=a.digest)throw new Exception("Download failed SHA-256 verification.");}
 }
 const string WebReleases="https://github.com/baraa123457/Nivaro/releases/";
 static Version LatestWebVersion(){
     var request=(HttpWebRequest)WebRequest.Create(WebReleases+"latest");
     request.UserAgent="Nivaro/"+Release;request.AllowAutoRedirect=false;request.Timeout=25000;
     using(var r=(HttpWebResponse)request.GetResponse()){
         var url=r.Headers["Location"]??"";
         var match=Regex.Match(url,"^"+Regex.Escape(WebReleases)+@"tag/v(\d{1,5}\.\d{1,5}\.\d{1,5})\z");
         if(!match.Success)throw new IOException("Cannot verify GitHub release version.");
         return Version.Parse(match.Groups[1].Value);
     }
 }
 sealed class UpdateInfo {
     public Version Version,Selected;
     public Asset File;
     public string WebPath;
 }
 static UpdateInfo CheckUpdate(Version selectedVersion){
     try{return DownloadApi(selectedVersion);}
     catch(WebException ex){
         var response=ex.Response as HttpWebResponse;
         if(response==null||((int)response.StatusCode!=403&&(int)response.StatusCode!=429))throw;
         response.Dispose();
         NivaroUpdate.Record("GitHub API limit. Checking public release assets.");
         return DownloadWeb(selectedVersion);
     }
 }
 static UpdateInfo DownloadWeb(Version selectedVersion){
     var v=selectedVersion??LatestWebVersion();
     if(selectedVersion==null&&v<=Release)return null;
     string asset="download/v"+v+"/Nivaro-"+v+".zip";
     string digest;
     using(var page=Request("expanded_assets/v"+v,false,true))
     using(var reader=new StreamReader(page.GetResponseStream())){
         var buf=new char[1048576];int n=reader.ReadBlock(buf,0,buf.Length);
         if(n==buf.Length)throw new IOException("Release page too large.");
         string row=new string(buf,0,n).Split(new[]{"</li>"},StringSplitOptions.None)
             .SingleOrDefault(x=>x.Contains("href=\"/baraa123457/Nivaro/releases/"+asset+"\""));
         var hash=Regex.Match(row??"",@">(?<hash>sha256:[a-f0-9]{64})</span>");
         if(!hash.Success)throw new IOException("GitHub ZIP checksum unavailable. Try again later.");
         digest=hash.Groups["hash"].Value;
     }
     using(var response=Request(asset,true,true,true)){
         if(response.ContentLength<=0||response.ContentLength>150000000)throw new IOException("Invalid ZIP size.");
         return new UpdateInfo{Version=v,Selected=selectedVersion,File=new Asset{size=response.ContentLength,digest=digest},WebPath=asset};
     }
 }
 static UpdateInfo DownloadApi(Version selectedVersion){
 ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
 Version version;Asset a;
 using(var response=Request(selectedVersion==null?"latest":"tags/v"+selectedVersion,false))
 using(var reader=new StreamReader(response.GetResponseStream())){
 char[] data=new char[1048576];int n=reader.ReadBlock(data,0,data.Length);
 if(n==data.Length)throw new Exception("Release metadata too large.");
 a=SelectAsset(new string(data,0,n),selectedVersion==null?Release:new Version(0,0,0),out version);if(selectedVersion!=null&&version!=selectedVersion)throw new Exception("Unexpected version.");}
 if(a==null)return null;
 return new UpdateInfo{Version=version,Selected=selectedVersion,File=a};
 }
 static PendingUpdate FetchUpdate(UpdateInfo info,Action<long> progress){
     HttpWebResponse response;
     try{response=info.WebPath==null?Request("assets/"+info.File.id,true):Request(info.WebPath,true,true);}
     catch(WebException ex){
         var res=ex.Response as HttpWebResponse;
         if(info.WebPath!=null||res==null||((int)res.StatusCode!=403&&(int)res.StatusCode!=429))throw;
         res.Dispose();
         response=Request("download/v"+info.Version+"/"+info.File.name,true,true);
     }
     using(response)return Receive(response,info.File,info.Selected,info.Version,progress);
 }
 static PendingUpdate Receive(HttpWebResponse response,Asset a,Version selectedVersion,Version version,Action<long> progress){
 string zip=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N")+".zip");
 try{
 using(var input=response.GetResponseStream())
 using(var file=new FileStream(zip,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.Read)){
 byte[] buf=new byte[65536];int count;
 while((count=input.Read(buf,0,buf.Length))>0){if(file.Position+count>a.size)throw new Exception("Unexpected download size.");file.Write(buf,0,count);progress(file.Position);}
 Verify(file,a);}
 return ExtractUpdate(zip,selectedVersion==null?Release:new Version(0,0,0),version);
 }finally{File.Delete(zip);}
 }
 System.Windows.Controls.Primitives.Popup releaseMenu;
 TextBlock updateStatus;
 Button checkRelease,otherRelease,restartButton,confirmDownload,cancelDownload;
 StackPanel choices;
 UpdateInfo preview;
 static string MB(long bytes){return (bytes/1000000.0).ToString("0.00")+" MB";}
 void CancelDownload(){
     preview=null;choices.Visibility=Visibility.Collapsed;
     Find<TextBlock>("UpdateLabel").Text="Check for updates";
     ShowStatus("Cancelled. No update downloaded.");
 }
 async void ConfirmDownload(){
     if(preview==null||closing||!checkRelease.IsEnabled)return;
     var info=preview;preview=null;
     choices.Visibility=Visibility.Collapsed;
     checkRelease.IsEnabled=otherRelease.IsEnabled=false;
     var label=Find<TextBlock>("UpdateLabel");
     int last=-1;
     Action<long> progress=bytes=>{
         int percent=(int)(bytes*100/info.File.size);
         if(last==percent)return;
         last=percent;
         w.Dispatcher.Invoke(new Action(()=>{
             label.Text=percent==100?"Verifying…":percent+"% downloaded";
             ShowStatus("Downloading v"+info.Version+"   "+percent+"%\n"+MB(bytes)+" / "+MB(info.File.size));
         }));
     };
     try{
         progress(0);
         var package=await Task.Run(()=>FetchUpdate(info,progress));
         Offer(package);
         if(!closing){checkRelease.IsEnabled=true;ApplyReady();}
     }catch(Exception ex){ShowStatus("Download failed. "+ex.Message,true);}
     finally{
         checkRelease.IsEnabled=otherRelease.IsEnabled=true;
         label.Text=ready==null?"Check for updates":"Update ready";
     }
 }
 StackPanel versions;

 Button MenuAction(string text,Action action){
 var button=new Button{Content=text,Background=new SolidColorBrush(Color.FromRgb(30,45,63)),Foreground=Brushes.White,FontSize=14,Margin=new Thickness(0,3,0,3),Style=(Style)w.Resources[typeof(Button)]};
 button.Click+=delegate{action();};return button;
 }
 void SetupReleaseMenu(Button anchor){
 var body=new StackPanel();
 body.Children.Add(new TextBlock{Text="Installed v"+Release,Foreground=Brushes.LightSteelBlue,Margin=new Thickness(4,0,0,10),FontSize=13});
 checkRelease=MenuAction("↻   Check for updates",()=>GithubUpdate());
 otherRelease=MenuAction("↶   Other versions",()=>GithubUpdate(true));
 body.Children.Add(checkRelease);body.Children.Add(otherRelease);
 versions=new StackPanel();
 body.Children.Add(new ScrollViewer{MaxHeight=170,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,Content=versions});
 updateStatus=new TextBlock{TextWrapping=TextWrapping.Wrap,FontSize=13,Margin=new Thickness(4,9,4,4)};
 body.Children.Add(updateStatus);

 choices=new StackPanel{Visibility=Visibility.Collapsed};
 confirmDownload=MenuAction("Download & update",ConfirmDownload);
 confirmDownload.Background=Brushes.MediumAquamarine;confirmDownload.Foreground=Brushes.MidnightBlue;
 cancelDownload=MenuAction("Cancel",CancelDownload);
 choices.Children.Add(confirmDownload);choices.Children.Add(cancelDownload);body.Children.Add(choices);
 restartButton=MenuAction("Restart & update",ApplyReady);
 restartButton.Visibility=Visibility.Collapsed;body.Children.Add(restartButton);
 releaseMenu=new System.Windows.Controls.Primitives.Popup{PlacementTarget=anchor,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom,HorizontalOffset=-140,VerticalOffset=6,AllowsTransparency=true,StaysOpen=false,PopupAnimation=System.Windows.Controls.Primitives.PopupAnimation.Fade,
 Child=new Border{Width=286,Background=new SolidColorBrush(Color.FromRgb(15,24,37)),BorderBrush=new SolidColorBrush(Color.FromRgb(58,80,104)),BorderThickness=new Thickness(1),CornerRadius=new CornerRadius(12),Padding=new Thickness(14),Child=body}};
 releaseMenu.Closed+=delegate{anchor.IsEnabled=true;};
 anchor.Click+=delegate{
 if((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift)!=0){if(checkRelease.IsEnabled)UpdateApp(anchor);return;}
 releaseMenu.IsOpen=true;if(preview==null)GithubUpdate();};
 anchor.PreviewMouseRightButtonUp+=delegate(object sender,System.Windows.Input.MouseButtonEventArgs e){e.Handled=true;releaseMenu.IsOpen=true;};
 w.Deactivated+=delegate{releaseMenu.IsOpen=false;};
 }
 void ShowStatus(string message,bool error=false){
 updateStatus.Text=message;updateStatus.Foreground=error?Brushes.LightSalmon:Brushes.Aquamarine;
 }
 static string Metadata(string endpoint){
 using(var response=Request(endpoint,false))
 using(var reader=new StreamReader(response.GetResponseStream())){
 char[] data=new char[1048576];int n=reader.ReadBlock(data,0,data.Length);
 if(n==data.Length)throw new Exception("Release metadata too large.");
 return new string(data,0,n);}
 }
 void ListVersions(string json){
 var serializer=new System.Web.Script.Serialization.JavaScriptSerializer();
 foreach(var entry in serializer.Deserialize<Latest[]>(json)){
 if(entry.draft||entry.prerelease||!Regex.IsMatch(entry.tag_name??"",@"\Av\d{1,5}\.\d{1,5}\.\d{1,5}\z"))continue;
 var v=Version.Parse(entry.tag_name.Substring(1));
 bool installed=v==Release;
 bool available=entry.assets!=null&&entry.assets.Any(a=>a.name=="Nivaro-"+v+".zip");
 var row=MenuAction("v"+v+(installed?"   Installed":available?"   View size":"   Source only"),()=>GithubUpdate(false,v));
 row.IsEnabled=available&&!installed;versions.Children.Add(row);}
 ShowStatus(versions.Children.Count==0?"No stable releases found.":"Selected releases replace this installation after restart.");
 }
 async void GithubUpdate(bool list=false,Version selectedVersion=null,bool background=false){
 if(!checkRelease.IsEnabled)return;
 checkRelease.IsEnabled=otherRelease.IsEnabled=false;
 versions.Children.Clear();
 preview=null;choices.Visibility=Visibility.Collapsed;
 restartButton.Visibility=Visibility.Collapsed;
 var label=Find<TextBlock>("UpdateLabel");
 label.Text="Checking…";ShowStatus(list?"Loading versions…":selectedVersion==null?"Checking for updates…":"Checking v"+selectedVersion+"…");
 try{

 ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
 if(list){var json=await Task.Run(()=>Metadata("?per_page=20"));ListVersions(json);return;}
 var info=await Task.Run(()=>CheckUpdate(selectedVersion));
 if(closing)return;
 if(info==null){ShowStatus("You have the latest available version.");return;}
 preview=info;
 label.Text="Update available";
 ShowStatus("Nivaro v"+info.Version+"   ·   "+MB(info.File.size)+"\nDownloading will restart Nivaro and disconnect the PC and phones.");
 choices.Visibility=Visibility.Visible;
 }catch(WebException e){
 var res=e.Response as HttpWebResponse;int status=res==null?0:(int)res.StatusCode;if(res!=null)res.Dispose();
 if(status==401||status==403||status==404){
 ShowStatus("GitHub HTTP "+status+". Check release availability or try again later.",true);
 label.Text="Retry update";
 }else ShowStatus(status==0?"Could not reach GitHub. Try again later.":"GitHub HTTP "+status+". Try again later.",true);
 }catch(Exception e){ShowStatus(e.Message,true);}
 finally{
 checkRelease.IsEnabled=otherRelease.IsEnabled=true;
 if(preview==null&&ready!=null){restartButton.Visibility=Visibility.Visible;label.Text="Update ready";}else if(label.Text=="Checking…")label.Text="Check for updates";}
 }

 async void UpdateApp(Button button){
 var picker=new Microsoft.Win32.OpenFileDialog{Title="Nivaro 0.8.55  /  Select a newer release ZIP",Filter="Nivaro release (*.zip)|*.zip",CheckFileExists=true};
 if(picker.ShowDialog(w)!=true)return;
 string zip=picker.FileName;
 if(MessageBox.Show(w,"Prepare this in-place update? You can choose when to restart. Only use a trusted ZIP. Publisher signatures are not verified.\n\n"+Path.GetFileName(zip),"Nivaro update",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
 button.IsEnabled=checkRelease.IsEnabled=otherRelease.IsEnabled=false;
 Find<TextBlock>("UpdateLabel").Text="Checking…";
 try{
 var package=await Task.Run(()=>ExtractUpdate(zip,Release));
 Offer(package);
 }catch(Exception e){MessageBox.Show(w,e.Message,"Nivaro update");}
 finally{button.IsEnabled=checkRelease.IsEnabled=otherRelease.IsEnabled=true;Find<TextBlock>("UpdateLabel").Text=ready==null?"Check for updates":"Update ready";}
 if(ready!=null&&!closing)releaseMenu.IsOpen=true;
 }

 static string storage=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Nivaro");
 static string logfile=Path.Combine(storage,"stability.log");
 static string slots=Path.Combine(storage,"slots.txt");
 static DateTime nextCheck;
 bool probing;
 string health="Waiting for a check";
 ListBox large;
 Window expanded;
 Button expand;
 TextBlock healthLabel;
 static void Log(string line){
 try{
 Directory.CreateDirectory(storage);
 if(File.Exists(logfile)&&new FileInfo(logfile).Length>1048576){File.Copy(logfile,logfile+".1",true);File.Delete(logfile);}
 File.AppendAllText(logfile,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")+"  "+line+Environment.NewLine);
 }catch(IOException){}catch(UnauthorizedAccessException){}
 }
 static async Task<string> Probe(){
 string router="no reply",tcp="timeout";
 using(var p=new Ping()){try{var r=await p.SendPingAsync("192.168.1.1",1200);if(r.Status==IPStatus.Success)router=r.RoundtripTime+" ms";}catch{}}
 using(var c=new TcpClient()){try{var sw=Stopwatch.StartNew();var task=c.ConnectAsync(IPAddress.Parse("1.1.1.1"),443);if(await Task.WhenAny(task,Task.Delay(2500))==task){await task;tcp=sw.ElapsedMilliseconds+" ms";}}catch{tcp="failed";}}
 return "Router "+router+"   /   Internet TCP "+tcp;
 }
 async void Sample(){
 if(probing||DateTime.Now<nextCheck)return;
 probing=true;nextCheck=DateTime.Now.AddSeconds(30);
 try{string mode=child==null?"PC off":"PC on";var s=await Probe();
 health=s;healthLabel.Text=s;Log(mode+"  "+LinkRate()+"  "+s+"  listeners "+devices.Count(x=>x.wg!=null));
 foreach(var d in devices.Where(x=>x.wanted)){
 long t=System.Threading.Interlocked.Read(ref d.last);
 Log("Phone "+(d.id+1)+"  "+(d.wg==null?"retrying":"listening")+"  last traffic "+(t==0?"unknown":new DateTime(t).ToString("HH:mm:ss"))+"  engine errors "+System.Threading.Interlocked.Exchange(ref d.errors,0));
 }}finally{probing=false;}
 }
 void OpenViewer(bool logs){
 if(!logs&&expanded!=null){if(expanded.WindowState==WindowState.Minimized)expanded.WindowState=WindowState.Normal;expanded.Activate();return;}
 var dialog=new Window{Owner=w,Title=logs?"Nivaro   /   Stability log":"Nivaro   /   Live domains",Width=810,Height=560,MinWidth=425,MinHeight=330,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=w.Background,Foreground=Brushes.White,Icon=w.Icon};
 var panel=new DockPanel{Margin=new Thickness(18)};
 var list=new ListBox{Background=w.Background,BorderThickness=new Thickness(0),FontFamily=new FontFamily("Consolas"),FontSize=logs?14:21,Foreground=Brushes.Aquamarine};
 var title=new TextBlock{Text=logs?"Stability log   /   Latest first":"Live domains",FontSize=21,Margin=new Thickness(0,0,0,14)};
 DockPanel.SetDock(title,Dock.Top);panel.Children.Add(title);
 if(logs){
 var open=new Button{Content="Open log folder",Padding=new Thickness(8),Margin=new Thickness(0,10,0,0),Height=36};
 open.Click+=delegate{Directory.CreateDirectory(storage);Process.Start("explorer.exe","\""+storage+"\"");};
 DockPanel.SetDock(open,Dock.Bottom);panel.Children.Add(open);
 var pulse=new DispatcherTimer{Interval=TimeSpan.FromSeconds(3)};
 long size=-1;
 Action load=delegate{try{if(File.Exists(logfile)){long n=new FileInfo(logfile).Length;if(n!=size){list.ItemsSource=File.ReadAllLines(logfile).Reverse().Take(500).ToArray();size=n;}}}catch(IOException){}};
 pulse.Tick+=delegate{load();};dialog.Closed+=delegate{pulse.Stop();};load();pulse.Start();
 }else{large=list;expanded=dialog;dialog.Closed+=delegate{large=null;expanded=null;};rendered=-1;Paint();title.Visibility=Visibility.Collapsed;}
 panel.Children.Add(list);dialog.Content=panel;ThemeTitle(dialog);dialog.Show();
 }
 void RemovePhone(Device d){
 DisablePhone(d,"Off");
 File.Delete(d.vault);File.Delete(d.vault+".endpoint");
 int ix=devices.IndexOf(d);chooser.SelectedIndex=-1;devices.RemoveAt(ix);chooser.Items.RemoveAt(ix);
 if(devices.Count==0)AddPhone(true);
 chooser.SelectedIndex=Math.Min(ix,devices.Count-1);addButton.IsEnabled=true;SavePhones();SaveNames();
 Log("Phone "+(d.id+1)+" removed and pairing revoked");
 }
 string FixedIP(Device d){
 
 string f=d.vault+".endpoint";
 if(!File.Exists(f))File.WriteAllText(f,d.hostIP);
 string ip=File.ReadAllText(f).Trim();IPAddress parsed;
 if(!ip.StartsWith("192.168.1.")||!IPAddress.TryParse(ip,out parsed)||parsed.ToString()!=ip)throw new Exception("Invalid saved endpoint.");
 return ip;}
 bool OtherEngine(){
 var own=devices.Where(x=>x.wg!=null).Select(x=>x.wg.Id).ToArray();
 return Active()||NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.OperationalStatus==OperationalStatus.Up&&n.Description.StartsWith("TAP-Windows",StringComparison.OrdinalIgnoreCase))||Process.GetProcessesByName("sing-box").Any(p=>!own.Contains(p.Id));
 }
 void VerifyPhoneStart(){
 if(child==null&&OtherEngine())throw new Exception("Close the other proxy first.");
 string s=UsingCdn?cdn.Host:domain.Text.Trim().ToLowerInvariant();
 if(!UsingCdn && !Valid(s))throw new Exception("Enter a valid hostname.");
 if(child==null&&!devices.Any(x=>x.wanted)){
 Check(s);currentDomain=s;if(!UsingCdn)File.WriteAllText(setting,s);
 }else if(!UsingCdn && !Valid(currentDomain))throw new Exception("Start the PC proxy once.");
 }

 static string root=NivaroUpdate.Target;
 static string engine=Path.Combine(root,"sing-box.exe");

 static string setting {get{
     var shared=RegistryMachineInstall();
     return Path.Combine(shared?storage:root,"LastSNI.txt");
 }}
 static bool RegistryMachineInstall(){
     var path=Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\Software\Nivaro","InstallPath",null) as string;
     return path!=null && String.Equals(path.TrimEnd('\\'),root.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase);
 }
 static Stream Resource(string n){return Assembly.GetExecutingAssembly().GetManifestResourceStream(n);}
 static bool Valid(string s){return s.Length<=253 && Regex.IsMatch(s,@"\A(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}\z");}
 static void Verify(string path,string hash){
 using(var f=File.OpenRead(path))using(var h=SHA256.Create())
 if(BitConverter.ToString(h.ComputeHash(f)).Replace("-","")!=hash)throw new Exception("Engine file changed. Extract a fresh copy.");}
 long lastRx,lastTx,lastSample;
 string LinkRate(){
 try{
 var adapter=NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(n=>n.Name=="Ethernet"&&n.OperationalStatus==OperationalStatus.Up);
 if(adapter==null){lastSample=0;return "Ethernet unavailable";}
 var stats=adapter.GetIPStatistics();long now=Stopwatch.GetTimestamp();
 double seconds=(now-lastSample)/(double)Stopwatch.Frequency;
 long rx=stats.BytesReceived,tx=stats.BytesSent;
 string result=lastSample==0||seconds<=0||rx<lastRx||tx<lastTx?"Ethernet sampling":String.Format("Ethernet {0:F1}s avg  down {1:F2} Mbps  up {2:F2} Mbps",seconds,(rx-lastRx)*8e-6/seconds,(tx-lastTx)*8e-6/seconds);
 lastRx=rx;lastTx=tx;lastSample=now;return result;
 }catch(NetworkInformationException){lastSample=0;return "Ethernet unavailable";}
 }
 static void Check(string domain,string loopHost=null){
 if(!UsingCdn && !Valid(domain))throw new Exception("Enter a hostname like speedtest.net without https:// or a path.");
 Verify(engine,"221A7ECB4E3CAA723F77976ED4E085D625F54D776D1425492AEEF4A90CB814D6");
 Verify(Path.Combine(root,"libcronet.dll"),"605AF9EFEB8DAEAB3926F6C3F34E0F075EDF31645E2952BE2E2A5DCA13A97FC2");

 using(var p=LaunchPc("check",domain,loopHost)){if(!p.WaitForExit(8000)||p.ExitCode!=0)throw new Exception("Configuration check failed.");}
 }

 Window w; TextBox domain,target; Button toggle,reset,ping; TextBlock state,detail,result,info;
 Process child; bool busy; int tries;
 DispatcherTimer timer=new DispatcherTimer();
 T Find<T>(string s) where T:class{return (T)w.FindName(s);}
 static bool Active(){return NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.Name=="PCProxy" && n.OperationalStatus==OperationalStatus.Up);}
 static bool Conflict(){return Active() || NetworkInterface.GetAllNetworkInterfaces().Any(n=>n.OperationalStatus==OperationalStatus.Up && n.Description.StartsWith("TAP-Windows",StringComparison.OrdinalIgnoreCase)) || Process.GetProcessesByName("sing-box").Length>0;}
 bool vpnPageActive;
 string pcState="Stopped",pcMessage="";
 void DrawControls(){
     var vpn=Find<Button>("VpnToggle");
     Find<StackPanel>("LoopSettings").IsEnabled=child==null;
     bool localRunning=child!=null&&!vpnPageActive;
     bool vpnRunning=child!=null&&vpnPageActive;
     toggle.Visibility=child==null?Visibility.Visible:Visibility.Collapsed;
     var pcStop=Find<Button>("ProxyStopPc");
     pcStop.Visibility=child==null?Visibility.Collapsed:Visibility.Visible;
     pcStop.Content=vpnRunning?"Stop VPN on PC only":"Stop proxy on PC only";
     toggle.Tag=localRunning?"stop":"play";
     ShowStopAll();
     vpn.Visibility=vpnRunning?Visibility.Collapsed:Visibility.Visible;
     Find<Button>("StopPcVpn").Visibility=vpnRunning?Visibility.Visible:Visibility.Collapsed;
     vpn.Tag=vpnRunning?"stop":"play";
     toggle.IsEnabled=!vpnRunning;
     vpn.IsEnabled=!localRunning;
     toggle.ToolTip=localRunning?"Stop local proxy":"Start local proxy";
     vpn.ToolTip=vpnRunning?"Stop VPN":"Start selected VPN";
     System.Windows.Automation.AutomationProperties.SetName(toggle,(string)toggle.ToolTip);
     System.Windows.Automation.AutomationProperties.SetName(vpn,(string)vpn.ToolTip);
     state.Text=localRunning?pcState:"Local proxy";
     detail.Text=vpnRunning?"VPN is active on this PC.":vpnPageActive?"Stopped":pcState+"  "+pcMessage;
     Find<TextBlock>("VpnName").Text=UsingCdn?"VPN   /   "+cdn.Label:"VPN";
     Find<TextBlock>("VpnStatus").Text=localRunning?"Stop the local proxy first.":!UsingCdn?"Select a server using Use.":vpnPageActive?pcState+"  "+pcMessage:"Ready to start";
 }
 void ToggleRoute(bool vpn){
     if(busy)return;
     busy=true;
     try{
         if(child!=null){
             if(vpn==vpnPageActive)StopPC();
             return;
         }
         if(vpn&&!UsingCdn){MessageBox.Show("Select Use beside a VPN server first.","Nivaro");return;}
         if(!vpn&&UsingCdn){
             if(!Valid(domain.Text.Trim().ToLowerInvariant())){domain.Focus();MessageBox.Show("Enter a local SNI hostname first.","Nivaro");return;}
             if(!CanSwitch())return;
             SelectMode(-1);
             if(UsingCdn)return;
         }
         vpnPageActive=vpn;
         Click();
     }catch(Exception e){Status("Action failed",e.Message,false);}
     finally{busy=false;}
 }
 void Status(string s,string msg,bool on){
     mobile.IsEnabled=true;
     pcState=s;pcMessage=msg;
     Find<System.Windows.Shapes.Ellipse>("Light").Fill=on&&!vpnPageActive?Brushes.Aquamarine:Brushes.LightSteelBlue;
     domain.IsEnabled=reset.IsEnabled=child==null&&!devices.Any(x=>x.wanted);
     DrawControls();
 }
 [DllImport("kernel32.dll")] static extern bool AttachConsole(uint pid);
 [DllImport("kernel32.dll")] static extern bool FreeConsole();
 [DllImport("kernel32.dll")] static extern bool SetConsoleCtrlHandler(IntPtr h,bool add);
 [DllImport("kernel32.dll")] static extern bool GenerateConsoleCtrlEvent(uint evt,uint group);
 static string NamesPath{get{return Path.Combine(storage,"names.txt");}}
 static System.Collections.Generic.Dictionary<int,string> ReadNames(){
 var map=new System.Collections.Generic.Dictionary<int,string>();
 try{if(File.Exists(NamesPath))foreach(var line in File.ReadAllLines(NamesPath)){
 int k=line.IndexOf(':');int id;
 if(k>0&&int.TryParse(line.Substring(0,k),out id)){
 string value=line.Substring(k+1);
 if(value.Length>0&&value.Length<=32&&!value.Any(char.IsControl))map[id]=value;
 }} }catch(IOException){}
 return map;
 }
 void SaveNames(){
 Directory.CreateDirectory(storage);
 string tmp=NamesPath+".new";
 File.WriteAllLines(tmp,devices.Where(x=>!string.IsNullOrEmpty(x.alias)).Select(x=>x.id+":"+x.alias));
 if(File.Exists(NamesPath))File.Replace(tmp,NamesPath,null);else File.Move(tmp,NamesPath);
 }
 void Rename(Device d,string name){
 name=name.Trim();
 if(name.Length==0||name.Length>32||name.Any(char.IsControl))throw new Exception("Enter a name from 1 to 32 characters.");
 string previous=d.alias;
 d.alias=name==d.DefaultName?null:name;
 try{SaveNames();}catch{d.alias=previous;throw;}
 d.Changed();Paint();
 }
 void EditPhone(){
 var d=selected;
 var win=new Window{Owner=w,Title="Nivaro   /   Rename phone",Width=396,SizeToContent=SizeToContent.Height,Background=w.Background,Foreground=Brushes.White,ResizeMode=ResizeMode.NoResize,WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false,Icon=w.Icon};
 var body=new StackPanel{Margin=new Thickness(22)};win.Content=body;
 body.Children.Add(new TextBlock{Text="Rename phone",FontSize=20,FontWeight=FontWeights.SemiBold});
 body.Children.Add(new TextBlock{Text="UDP "+d.port+"   /   Pairing stays the same",Foreground=Brushes.LightSteelBlue,Margin=new Thickness(0,4,0,14)});
 var box=new TextBox{Text=d.Label,MaxLength=32,FontSize=16,Style=(Style)w.Resources[typeof(TextBox)]};body.Children.Add(box);
 var row=new System.Windows.Controls.Primitives.UniformGrid{Rows=1,Margin=new Thickness(0,16,0,0)};
 var cancel=new Button{Content="Cancel",IsCancel=true,Background=Brushes.LightSteelBlue,Margin=new Thickness(0,0,5,0),Style=(Style)w.Resources[typeof(Button)]};
 var save=new Button{Content="Save name",IsDefault=true,Margin=new Thickness(5,0,0,0),Style=(Style)w.Resources[typeof(Button)]};
 row.Children.Add(cancel);row.Children.Add(save);body.Children.Add(row);
 box.TextChanged+=delegate{save.IsEnabled=!string.IsNullOrWhiteSpace(box.Text);};
 win.Loaded+=delegate{box.Focus();box.SelectAll();};
 save.Click+=delegate{try{Rename(d,box.Text);win.DialogResult=true;}catch(Exception ex){MessageBox.Show(win,ex.Message,"Rename phone");}};
 ThemeTitle(win);win.ShowDialog();
 }

 public class Device:System.ComponentModel.INotifyPropertyChanged{
 public event System.ComponentModel.PropertyChangedEventHandler PropertyChanged;
 public void Changed(){if(PropertyChanged!=null)PropertyChanged(this,new System.ComponentModel.PropertyChangedEventArgs("Label"));}
 public string alias;
 public string DefaultName{get{return "Phone "+(id+1);}}
 public string Label{get{return string.IsNullOrEmpty(alias)?DefaultName:alias;}}
 
 public int id,miss,retries,errors;
 public bool monitor,wanted,firewall;
 public Process wg;
 public string[] keys;
 public string hostIP;
 public string note="Off. Enable this phone and scan its own QR code.";
 public DateTime retry,started;
 public long last;
 public string port{get{return (51820+id).ToString();}}
 public string rule{get{return "Nivaro phone UDP "+port;}}
 public string vault{get{if(selftest)return Path.Combine(storage,"test"+id+".bin");return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PCProxy13","phone"+(id+1)+".bin");}}
 public readonly System.Collections.Generic.List<string> rows=new System.Collections.Generic.List<string>();
 public int version;
 public void Read(object sender,DataReceivedEventArgs e){
 if(e.Data==null||sender!=wg)return;if(e.Data.Contains("ERROR")||e.Data.Contains("FATAL"))System.Threading.Interlocked.Increment(ref errors);
 if(e.Data.Contains("inbound connection from 10.")||e.Data.Contains("inbound packet connection from 10."))System.Threading.Interlocked.Exchange(ref last,DateTime.Now.Ticks);
 if(!monitor)return;
 string host=DomainFrom(e.Data);
 if(host==null)return;
 lock(rows){
 if(!monitor||sender!=wg)return;
 rows.RemoveAll(x=>x.EndsWith("    "+host,StringComparison.Ordinal));
 rows.Insert(0,DateTime.Now.ToString("HH:mm:ss")+"    "+host);
 if(rows.Count>60)rows.RemoveAt(60);version++;
 }}
 public void Clear(){lock(rows){rows.Clear();version++;}}
 }
 static string DomainFrom(string line){
 var m=Regex.Match(line,@"sniffed protocol: (?:tls|http|quic), domain: ([A-Za-z0-9.-]{1,253})(?:\s|,|$)");
 if(!m.Success)return null;var s=m.Groups[1].Value.TrimEnd('.').ToLowerInvariant();return Valid(s)?s:null;}
 System.Collections.Generic.List<Device> devices=new System.Collections.Generic.List<Device>();
 const int MaxCount=65536-51820;
 static bool selftest;
 static string settings=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"PCProxy14","phones.txt");
 static string Prefix(int id){return "10."+(94+(12+id)/256)+"."+((12+id)%256)+".";}
 void SavePhones(){
 if(selftest)return;
 try{Directory.CreateDirectory(storage);File.WriteAllLines(slots,devices.Select(x=>x.id+":"+(x.monitor?"1":"0")));}
 catch(Exception){MessageBox.Show("Could not save the phone list. Changes will last for this session.");}}
 void AddPhone(bool show,int id=-1){
 if(devices.Count>=MaxCount)return;
 if(id<0){var used=new System.Collections.Generic.HashSet<int>(devices.Select(x=>x.id));id=0;while(used.Contains(id))id++;}var d=new Device{id=id,monitor=show};devices.Add(d);
 if(File.Exists(d.vault))d.note="Saved pairing. Use the existing WireGuard profile for this phone.";
 chooser.Items.Add(d);
 addButton.IsEnabled=devices.Count<MaxCount;
 }
 Device selected;
 Button mobile,code,forget,clearButton,addButton;
 TextBlock phoneStatus,summary;
 CheckBox monitor;

 ComboBox chooser;
 Window pop;
 string currentDomain;
 int rendered=-1;
 void Paint(){
 var d=selected;if(d==null)return;BulkState();
 mobile.IsEnabled=true;domain.IsEnabled=reset.IsEnabled=child==null&&!devices.Any(x=>x.wanted);
 mobile.Content=d.wanted?"Stop phone":"Enable phone";
 code.IsEnabled=d.wg!=null&&!d.wg.HasExited;
 forget.IsEnabled=true;
 monitor.IsEnabled=!d.wanted;monitor.IsChecked=d.monitor;
 long last=System.Threading.Interlocked.Read(ref d.last);
 phoneStatus.Text=d.note+(d.wg==null?"":(last==0?"\nWaiting for phone traffic.":"\nLast traffic at "+new DateTime(last).ToString("HH:mm:ss")));
 summary.Text=devices.Count(x=>x.wg!=null&&!x.wg.HasExited)+" / "+devices.Count+" listening";
 expand.Visibility=clearButton.Visibility=d.monitor?Visibility.Visible:Visibility.Collapsed;
 if(large!=null){
 lock(d.rows){
 if(!d.monitor){large.ItemsSource=null;rendered=-1;}
 else if(rendered!=d.version){large.ItemsSource=d.rows.ToArray();rendered=d.version;}}
 expanded.Title="Nivaro   /   "+d.Label+"   /   "+(d.monitor?"Live domains":"Domains off");}
 }
 void TearDown(Device d){
 if(pop!=null&&selected==d)pop.Close();
 var p=d.wg;d.wg=null;
 if(p!=null){try{if(!p.HasExited){p.Kill();p.WaitForExit(1600);}}catch(InvalidOperationException){}p.Dispose();}
 if(d.firewall)try{Allow(false,d);}catch{d.note="Check the firewall rule for UDP "+d.port;}
 d.keys=null;d.last=0;d.miss=0;
 }
 void DisablePhone(Device d,string text){
 if(d.wanted)Log("Phone "+(d.id+1)+" stopped: "+text);d.wanted=false;d.note=text;TearDown(d);d.Clear();Paint();
 }
 void EnablePhone(Device d){
 VerifyPhoneStart();
 d.hostIP=Home();if(d.hostIP==null)throw new Exception("Connect Ethernet to 192.168.1.1 first.");
 if(PortOpen(d))throw new Exception("UDP "+d.port+" is busy.");
 d.keys=GetKeys(d);string fixedAddress=FixedIP(d);Validate(d.keys,currentDomain,d);
 d.wg=Peer("run",d.keys,currentDomain,d);
 if(d.wg.WaitForExit(550)||!PortOpen(d))throw new Exception("WireGuard startup failed on UDP "+d.port);
 Allow(true,d);d.started=DateTime.Now;d.wanted=true;d.miss=0;
 Log("Phone "+(d.id+1)+" listening on UDP "+d.port);d.note="Listening   "+d.hostIP+":"+d.port+(fixedAddress==d.hostIP?"   /   IPv4":"   /   Update phone endpoint IP");
 Paint();}
 static bool PortOpen(Device d){return IPGlobalProperties.GetIPGlobalProperties().GetActiveUdpListeners().Any(a=>a.Port==51820+d.id);}
 void RefreshPhones(){
 string ip=Home();bool active=true;
 foreach(var d in devices.Where(x=>x.wanted)){
 if(d.wg!=null){
 if(!d.wg.HasExited&&active&&ip==d.hostIP&&PortOpen(d)){d.miss=0;if((DateTime.Now-d.started).TotalSeconds>60)d.retries=0;continue;}
 if(!d.wg.HasExited&&ip==null&&++d.miss<10)continue;
 if(ip!=null&&ip!=d.hostIP){DisablePhone(d,"IP changed. Update Endpoint on the phone to "+ip+":"+d.port);continue;}
 Log("Phone "+(d.id+1)+" restarting: "+(d.wg.HasExited?"engine exited "+d.wg.ExitCode:ip==null?"Ethernet unavailable":"UDP listener unavailable"));TearDown(d);d.retry=DateTime.Now.AddSeconds(2);d.note="Waiting to reconnect...";
 }else if(active&&ip!=null&&DateTime.Now>=d.retry){
 if(d.retries>=4){DisablePhone(d,"Retry limit reached. Check Ethernet and enable again.");continue;}
 d.retries++;Log("Phone "+(d.id+1)+" retry "+d.retries);
 try{EnablePhone(d);}catch(Exception e){TearDown(d);d.retry=DateTime.Now.AddSeconds(3*d.retries);d.note="Retry "+d.retries+" / 4   "+e.Message;}
 }}
 Paint();}
 Button allPhones, disableAll;
 System.Collections.Generic.Queue<Device> pending=new System.Collections.Generic.Queue<Device>();
 int failed;
 void ShowStopAll(){
     Find<Button>("ProxyStopAll").Visibility=Find<Button>("StopEverything").Visibility=child!=null||pending.Count>0||devices.Any(d=>d.wanted||d.wg!=null)?Visibility.Visible:Visibility.Collapsed;
 }
 void BulkState(){
 ShowStopAll();
 disableAll.IsEnabled=pending.Count>0 || devices.Any(x=>x.wanted);
 bool available=devices.Any(x=>!x.wanted);
 allPhones.IsEnabled=pending.Count==0&&available;
 allPhones.Content=pending.Count>0?"Starting "+pending.Count+"...":available?"Enable all phones":"All enabled";
 }
 void StartNext(Action<Device> start){
 if(pending.Count==0)return;
 var d=pending.Dequeue();
 if(devices.Contains(d)&&!d.wanted){
 try{d.retries=0;start(d);}
 catch(Exception ex){failed++;DisablePhone(d,ex.Message);Log("Phone "+(d.id+1)+" could not start");}}
 Paint();
 if(pending.Count==0&&failed>0&&!selftest)MessageBox.Show(failed+" phone(s) could not start. Select each phone to check its status.","Nivaro");
 }
 void StopPhones(){
     pending.Clear();
     foreach(var phone in devices.Where(x=>x.wanted||x.wg!=null).ToArray())
         DisablePhone(phone,"Off. Disconnect WireGuard on this phone.");
     Paint();
 }
 void SetupPhone(){
 allPhones=Find<Button>("AllPhones");
 disableAll=Find<Button>("DisableAll");
 RoutedEventHandler stopBoth=delegate{
     if(busy)return;
     busy=true;
     try{
         StopPhones();
         StopPC();
         Status("All stopped","PC and phone listeners off.",false);
     }finally{busy=false;}
 };
 Find<Button>("StopEverything").Click+=stopBoth;
 Find<Button>("ProxyStopAll").Click+=stopBoth;
 Find<Button>("ProxyStopPc").Click+=delegate{if(child!=null)ToggleRoute(vpnPageActive);};
 disableAll.Click+=delegate{StopPhones();};
 allPhones.Click+=delegate{
 if(pending.Count!=0)return;
 failed=0;foreach(var item in devices.Where(x=>!x.wanted))pending.Enqueue(item);
 BulkState();};
 mobile=Find<Button>("Mobile");code=Find<Button>("Code");forget=Find<Button>("Forget");phoneStatus=Find<TextBlock>("PhoneStatus");
 addButton=Find<Button>("AddPhone");clearButton=Find<Button>("Clear");monitor=Find<CheckBox>("Monitor");summary=Find<TextBlock>("Summary");chooser=Find<ComboBox>("Chooser");
 expand=Find<Button>("Expand");expand.Click+=delegate{OpenViewer(false);};
 healthLabel=Find<TextBlock>("Health");Find<Button>("Log").Click+=delegate{OpenViewer(true);};
 if(!selftest&&File.Exists(slots)){
 foreach(var line in File.ReadAllLines(slots)){var pair=line.Split(':');int id;if(pair.Length==2&&int.TryParse(pair[0],out id)&&id>=0&&id<MaxCount&&!devices.Any(x=>x.id==id))AddPhone(pair[1]=="1",id);}}
 if(devices.Count==0){
 string flags="1";
 if(!selftest&&File.Exists(settings))try{var v=File.ReadAllText(settings);if(v.Length>0&&v.Length<=MaxCount&&v.All(c=>c=='0'||c=='1'))flags=v;}catch(IOException){}
 foreach(char ch in flags)AddPhone(ch=='1');}
 var names=ReadNames();
 foreach(var dev in devices)if(names.ContainsKey(dev.id)){dev.alias=names[dev.id];dev.Changed();}
 Find<Button>("Rename").Click+=delegate{EditPhone();};
 Find<Button>("AddPhone").Click+=delegate{AddPhone(true);chooser.SelectedIndex=devices.Count-1;SavePhones();};
 chooser.SelectionChanged+=delegate{if(chooser.SelectedIndex<0)return;selected=devices[chooser.SelectedIndex];rendered=-1;Paint();};chooser.SelectedIndex=0;
 monitor.Click+=delegate{
 var d=selected;
 if(monitor.IsChecked==true&&MessageBox.Show("Only use this on your own phone or with its user's permission. Visible web domains, including background requests, will appear live on this PC. No page contents or full URLs are saved. Continue?","Domain view for "+d.Label,MessageBoxButton.YesNo,MessageBoxImage.Information,MessageBoxResult.No)!=MessageBoxResult.Yes)monitor.IsChecked=false;
 d.monitor=monitor.IsChecked==true;d.Clear();SavePhones();Paint();};
 clearButton.Click+=delegate{selected.Clear();Paint();};
 mobile.Click+=delegate{var d=selected;try{if(d.wanted)DisablePhone(d,"Off. Disconnect WireGuard on this phone.");else{d.retries=0;EnablePhone(d);}}catch(Exception e){DisablePhone(d,e.Message);}};
 code.Click+=delegate{try{ShowQR();}catch(Exception e){MessageBox.Show(e.Message);}};
 forget.Click+=delegate{var d=selected;if(MessageBox.Show("Stop "+d.Label+" (UDP "+d.port+") and permanently revoke its QR keys? This also invalidates its old V13/V14 pairing. Remove the tunnel from the phone separately.","Delete phone",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)==MessageBoxResult.Yes){try{RemovePhone(d);}catch(Exception e){MessageBox.Show(e.Message);}}};
 }

 static string Home(){
 foreach(var n in NetworkInterface.GetAllNetworkInterfaces()){
 if(n.Name!="Ethernet"||n.OperationalStatus!=OperationalStatus.Up)continue;
 var props=n.GetIPProperties();
 if(!props.GatewayAddresses.Any(g=>g.Address.ToString()=="192.168.1.1"))continue;
 foreach(var a in props.UnicastAddresses)if(a.Address.AddressFamily==AddressFamily.InterNetwork&&a.Address.ToString().StartsWith("192.168.1.")&&a.IPv4Mask.ToString()=="255.255.255.0")return a.Address.ToString();
 }return null;}
 static string[] KeyPair(){
 using(var p=Process.Start(new ProcessStartInfo(engine,"generate wg-keypair"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,WorkingDirectory=root})){
 var txt=p.StandardOutput.ReadToEnd();p.WaitForExit();
 var a=Regex.Matches(txt,@"[A-Za-z0-9+/]{43}=").Cast<Match>().Select(m=>m.Value).ToArray();
 if(a.Length!=2||p.ExitCode!=0)throw new Exception("Could not create a WireGuard key.");return a;}}
 static string[] GetKeys(Device d){string vault=d.vault;
 if(!File.Exists(vault)){
 var data=KeyPair().Concat(KeyPair()).ToArray();
 Directory.CreateDirectory(Path.GetDirectoryName(vault));
 File.WriteAllBytes(vault,ProtectedData.Protect(System.Text.Encoding.ASCII.GetBytes(string.Join(",",data)),null,DataProtectionScope.CurrentUser));}
 var k=System.Text.Encoding.ASCII.GetString(ProtectedData.Unprotect(File.ReadAllBytes(vault),null,DataProtectionScope.CurrentUser)).Split(',');
 if(k.Length!=4||k.Any(x=>!Regex.IsMatch(x,@"^[A-Za-z0-9+/]{43}=$")))throw new Exception("Invalid saved pairing. Reset the phone keys.");return k;}
 static string Client(string[] k,string ip,int id=0){
 return "[Interface]\nPrivateKey = "+k[2]+"\nAddress = "+Prefix(id)+"2/32\nDNS = 1.1.1.1, 1.0.0.1\nMTU = 1280\n\n[Peer]\nPublicKey = "+k[1]+"\nEndpoint = "+ip+":"+(51820+id)+"\nAllowedIPs = 0.0.0.0/0\nPersistentKeepalive = 15\n";}
 static Process Peer(string verb,string[] k,string name,Device d){
 string json;using(var r=new StreamReader(Resource(d.monitor?"activity":"phone")))json=r.ReadToEnd().Replace("10.94.12.",Prefix(d.id)).Replace("51820",d.port).Replace("$SERVER",k[0]).Replace("$CLIENT",k[3]).Replace("$SNI",name);
 var p=Process.Start(new ProcessStartInfo(engine,verb+" -c stdin"){UseShellExecute=false,CreateNoWindow=true,WorkingDirectory=root,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true});
 try{Protect(p);if(verb=="run"){p.OutputDataReceived+=d.Read;p.ErrorDataReceived+=d.Read;}p.BeginOutputReadLine();p.BeginErrorReadLine();p.StandardInput.Write(ApplyCdn(json));p.StandardInput.Close();return p;}
 catch{if(!p.HasExited)p.Kill();p.Dispose();throw;}}
 static void Validate(string[] k,string s,Device d){
 using(var p=Peer("check",k,s,d)){if(!p.WaitForExit(6000)||p.ExitCode!=0)throw new Exception("WireGuard check failed.");}}
 void Allow(bool enable,Device d){string rule=d.rule;
 dynamic policy=Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2"));
 try{policy.Rules.Remove(rule);}catch(FileNotFoundException){}
 d.firewall=false;if(!enable)return;
 dynamic r=Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule"));
 r.Name=rule;r.ApplicationName=engine;r.Protocol=17;r.LocalPorts=d.port;r.LocalAddresses=d.hostIP;
 r.RemoteAddresses="192.168.1.0/255.255.255.0";r.InterfaceTypes="LAN";r.Direction=1;r.Action=1;r.Profiles=7;r.Enabled=true;
 policy.Rules.Add(r);d.firewall=true;}
 void ShowQR(){
 var d=selected;if(d.wg==null||d.wg.HasExited)return;
 var sheet=new StackPanel{Margin=new Thickness(20)};
 sheet.Children.Add(new TextBlock{Text="Pair "+d.Label,FontSize=22,FontWeight=FontWeights.Bold});
 sheet.Children.Add(new TextBlock{Text="WireGuard   +   >   Create from QR code",Margin=new Thickness(0,6,0,12)});
 sheet.Children.Add(new TextBlock{Text=d.monitor?"Domain activity   •   ON":"Domain activity   •   OFF",FontSize=13,Foreground=Brushes.Aquamarine});
 var img=new Image{Source=new PairCode(Client(d.keys,FixedIP(d),d.id)).Image(),Width=365,Height=365};
 RenderOptions.SetBitmapScalingMode(img,BitmapScalingMode.NearestNeighbor);sheet.Children.Add(img);
 sheet.Children.Add(new TextBlock{Text="Private key inside. Do not share or screenshot this code.",Margin=new Thickness(0,12,0,8),FontSize=13});
 var done=new Button{Content="Hide code",Height=38};sheet.Children.Add(done);
 pop=new Window{Title="Private pairing",Owner=w,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=w.Background,Foreground=Brushes.White,Content=sheet,SizeToContent=SizeToContent.WidthAndHeight,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false};
 done.Click+=delegate{pop.Close();};pop.Icon=w.Icon;ThemeTitle(pop);pop.ShowDialog();pop=null;img.Source=null;
 }
 [DllImport("kernel32.dll",SetLastError=true)] static extern IntPtr CreateJobObject(IntPtr attrs,string name);
 [DllImport("kernel32.dll",SetLastError=true)] static extern bool SetInformationJobObject(IntPtr job,int type,IntPtr data,uint size);
 [DllImport("kernel32.dll",SetLastError=true)] static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
 [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);
 static IntPtr job=IntPtr.Zero;
 static void Protect(Process p){
 if(job==IntPtr.Zero){
 // x64 JOBOBJECT_EXTENDED_LIMIT_INFORMATION with KILL_ON_JOB_CLOSE.
 IntPtr data=Marshal.AllocHGlobal(144);
 try{
 Marshal.Copy(new byte[144],0,data,144);Marshal.WriteInt32(data,16,0x2000);
 IntPtr handle=CreateJobObject(IntPtr.Zero,null);
 if(handle==IntPtr.Zero||!SetInformationJobObject(handle,9,data,144)){
 if(handle!=IntPtr.Zero)CloseHandle(handle);throw new Exception("Could not create the process guard.");}
 job=handle;
 }finally{Marshal.FreeHGlobal(data);}
 }
 if(!AssignProcessToJobObject(job,p.Handle))throw new Exception("Could not attach the process guard.");
 }


 void Stop(){
 pending.Clear();
 foreach(var d in devices)DisablePhone(d,"App closed");
 liveTimer.Stop();liveRunning=false;
 timer.Stop();StopPC();}
 void StopPC(){
 if(child!=null){Log("PC proxy stopped");
 try{if(!child.HasExited){
 if(AttachConsole((uint)child.Id)){
 try{if(SetConsoleCtrlHandler(IntPtr.Zero,true)){GenerateConsoleCtrlEvent(0,0);child.WaitForExit(2500);}}finally{FreeConsole();}
 }
 if(!child.HasExited){child.Kill();child.WaitForExit(2000);}
 }}catch(InvalidOperationException){}
 child.Dispose();child=null;
 }
 Status(vpnPageActive?"PC VPN off":"PC proxy off","Phone listeners run independently.",false);
 }
 void Click(){
 if(child!=null){StopPC();return;}
 if(OtherEngine()){Status("Another tunnel is active","Stop the earlier version or disconnect the other tunnel first. Nivaro will leave it running.",false);return;}
 string s=UsingCdn?cdn.Host:domain.Text.Trim().ToLowerInvariant();
 string host=!UsingCdn && Find<CheckBox>("LoopEnabled").IsChecked==true?Find<TextBox>("LoopHost").Text.Trim().ToLowerInvariant():null;
 Check(s,host);currentDomain=s;
 if(!UsingCdn)File.WriteAllText(setting,s);
 child=LaunchPc("run",s,host);Log(UsingCdn?"PC remote proxy engine started":host==null?"PC local engine started":"PC local WebSocket started");tries=0;
 if(!UsingCdn)try{Directory.CreateDirectory(storage);File.WriteAllText(Path.Combine(storage,"local-ws.txt"),host??"");}catch(IOException){Log("Could not save WebSocket preference");}
 Status("Starting","Waiting for the PCProxy adapter...",false);timer.Start();
 }
 void Tick(){
 StartNext(EnablePhone);
 if(devices.Any(x=>x.wanted))RefreshPhones();
 if(child!=null||devices.Any(x=>x.wanted))Sample();
 if(child==null)return;
 if(child.HasExited){int code=child.ExitCode;Log("PC engine exit code "+code);StopPC();Status("Engine exited","Exit code "+code+". Use Start.cmd for detailed messages.",false);return;}
 if(Active()){Status("Tunnel active",UsingCdn?(cdn.Kind!=null?cdn.Kind+"   /   IPv4":cdn.Https?"HTTPS proxy   /   TCP   /   IPv4":cdn.Protocol+"   /   WS   /   IPv4"):"Nivaro IPv4   /   Cloudflare DNS configured",true);tries=0;}
 else if(++tries>=60){Log("PC adapter timeout");StopPC();Status("Adapter unavailable","Check for another VPN, then try again.",false);}
 }
 DispatcherTimer liveTimer=new DispatcherTimer();
 bool liveRunning,liveProbing;
 string liveProto="UDP";
 IPAddress liveTargetIp;
 string liveTargetHost;
 int liveSent,liveLost,liveConsecLoss,liveLogCount;
 long liveLastRtt=-1,liveMin=long.MaxValue,liveMax=0,liveSum=0,liveOk=0;
 double liveJitter=0,liveMaxJitter=0;
 readonly System.Collections.Generic.Queue<long> liveWindow=new System.Collections.Generic.Queue<long>();
 const int LiveWindowSize=30;
 TextBlock liveLatency,liveLatencySub,liveJitterText,liveJitterSub,liveLoss,liveLossSub,liveInfo,monitorStatus;
 Button liveToggle,liveReset,protoUdp,protoIcmp,protoTcp;
 static readonly Random liveRng=new Random();
 static byte[] BuildDnsQuery(out ushort txId){
  lock(liveRng){txId=(ushort)liveRng.Next(1,65535);}
  // Standard DNS A query for "example.com" (RD=1)
  byte[] q=new byte[]{
   (byte)(txId>>8),(byte)(txId&0xFF),
   0x01,0x00, 0x00,0x01, 0x00,0x00, 0x00,0x00, 0x00,0x00,
   7,(byte)'e',(byte)'x',(byte)'a',(byte)'m',(byte)'p',(byte)'l',(byte)'e',
   3,(byte)'c',(byte)'o',(byte)'m',
   0x00, 0x00,0x01, 0x00,0x01
  };
  return q;
 }
 static async Task<long> ProbeUdpDnsAsync(IPAddress ip,int timeoutMs){
  ushort txId;byte[] query=BuildDnsQuery(out txId);
  using(var client=new UdpClient(AddressFamily.InterNetwork)){
   try{
    client.Connect(ip,53);
    var sw=Stopwatch.StartNew();
    await client.SendAsync(query,query.Length);
    var recv=client.ReceiveAsync();
    if(await Task.WhenAny(recv,Task.Delay(timeoutMs))!=recv)return -1;
    var res=await recv;
    sw.Stop();
    if(res.Buffer==null||res.Buffer.Length<12)return -1;
    ushort rId=(ushort)((res.Buffer[0]<<8)|res.Buffer[1]);
    if(rId!=txId)return -1;
    return sw.ElapsedMilliseconds;
   }catch{return -1;}
  }
 }
 static async Task<long> ProbeIcmpAsync(IPAddress ip,int timeoutMs){
  using(var probe=new Ping()){
   try{
    var r=await probe.SendPingAsync(ip,timeoutMs);
    return r.Status==IPStatus.Success?r.RoundtripTime:-1;
   }catch{return -1;}
  }
 }
 static async Task<long> ProbeTcpAsync(IPAddress ip,int timeoutMs){
  using(var c=new TcpClient(AddressFamily.InterNetwork)){
   try{
    var sw=Stopwatch.StartNew();
    var t=c.ConnectAsync(ip,443);
    if(await Task.WhenAny(t,Task.Delay(timeoutMs))!=t)return -1;
    await t;sw.Stop();
    return sw.ElapsedMilliseconds;
   }catch{return -1;}
  }
 }
 static async Task<IPAddress> ResolveTargetAsync(string rawHost){
  string host=(rawHost??"").Trim().ToLowerInvariant();if(host=="")host="8.8.8.8";
  IPAddress ip;
  if(!IPAddress.TryParse(host,out ip)){
   if(!Valid(host))throw new Exception("Enter an IPv4 address or hostname.");
   var dns=Dns.GetHostAddressesAsync(host);
   if(await Task.WhenAny(dns,Task.Delay(4000))!=dns)throw new Exception("DNS timeout.");
   ip=(await dns).FirstOrDefault(a=>a.AddressFamily==AddressFamily.InterNetwork);
  }
  if(ip==null||ip.AddressFamily!=AddressFamily.InterNetwork)throw new Exception("No IPv4 address found.");
  return ip;
 }
 void SelectProto(string proto){
  liveProto=proto;
  var activeBg=new SolidColorBrush(Color.FromRgb(101,227,187));
  var activeFg=new SolidColorBrush(Color.FromRgb(9,27,32));
  var idleBg=new SolidColorBrush(Color.FromRgb(34,50,75));
  var idleFg=new SolidColorBrush(Color.FromRgb(202,240,255));
  protoUdp.Background=proto=="UDP"?activeBg:idleBg;protoUdp.Foreground=proto=="UDP"?activeFg:idleFg;
  protoIcmp.Background=proto=="ICMP"?activeBg:idleBg;protoIcmp.Foreground=proto=="ICMP"?activeFg:idleFg;
  protoTcp.Background=proto=="TCP"?activeBg:idleBg;protoTcp.Foreground=proto=="TCP"?activeFg:idleFg;
  if(liveRunning){ResetLiveStats();liveInfo.Text="Switched to "+proto+" ("+(liveTargetIp!=null?liveTargetIp.ToString():target.Text.Trim())+"). Sampling every 1s...";}
  else liveInfo.Text=(proto=="UDP"?"UDP DNS probe on port 53":proto=="ICMP"?"ICMP echo probe":"TCP connect probe on port 443")+" every 1s to the target below. Keep running during a voice call.";
 }
 void ResetLiveStats(){
  liveSent=liveLost=liveConsecLoss=liveLogCount=0;
  liveLastRtt=-1;liveMin=long.MaxValue;liveMax=0;liveSum=0;liveOk=0;
  liveJitter=0;liveMaxJitter=0;liveWindow.Clear();
  liveLatency.Text="-- ms";liveLatencySub.Text="avg --  min --";
  liveJitterText.Text="-- ms";liveJitterSub.Text="peak -- ms";
  liveLoss.Text="--%";liveLossSub.Text="0 / 0 lost";
  liveLatency.Foreground=liveJitterText.Foreground=liveLoss.Foreground=Brushes.White;
  if(!liveRunning){monitorStatus.Text="Idle";monitorStatus.Foreground=new SolidColorBrush(Color.FromRgb(145,164,190));}
 }
 async void ToggleLiveMonitor(){
  if(liveRunning){
   liveRunning=false;liveTimer.Stop();
   liveToggle.Content="Start live";liveToggle.Background=new SolidColorBrush(Color.FromRgb(101,227,187));
   monitorStatus.Text="Stopped";monitorStatus.Foreground=new SolidColorBrush(Color.FromRgb(145,164,190));
   Log("Live monitor stopped ("+liveProto+" "+liveTargetHost+"): sent "+liveSent+", lost "+liveLost+", jitter "+liveJitter.ToString("F1")+" ms");
   return;
  }
  liveToggle.IsEnabled=false;
  try{
   string raw=target.Text.Trim();if(raw=="")raw="8.8.8.8";
   liveTargetIp=await ResolveTargetAsync(raw);
   liveTargetHost=raw;
   ResetLiveStats();
   liveRunning=true;
   liveToggle.Content="Stop live";liveToggle.Background=Brushes.LightSalmon;
   monitorStatus.Text="Monitoring";monitorStatus.Foreground=Brushes.Aquamarine;
   liveInfo.Text=liveProto+" probe -> "+liveTargetIp+(liveProto=="UDP"?":53":liveProto=="TCP"?":443":"")+" every 1s ("+(child==null?"PC off":"PC on")+").";
   Log("Live monitor started ("+liveProto+" "+liveTargetIp+", "+(child==null?"PC off":"PC on")+")");
   liveTimer.Start();
   await LiveTick();
  }catch(Exception ex){
   liveInfo.Text=ex.Message;
   monitorStatus.Text="Error";monitorStatus.Foreground=Brushes.LightSalmon;
  }finally{liveToggle.IsEnabled=true;}
 }
 async Task LiveTick(){
  if(!liveRunning||liveProbing||liveTargetIp==null)return;
  liveProbing=true;
  try{
   string proto=liveProto;
   IPAddress ip=liveTargetIp;
   long rtt=proto=="UDP"?await ProbeUdpDnsAsync(ip,900):proto=="ICMP"?await ProbeIcmpAsync(ip,900):await ProbeTcpAsync(ip,900);
   if(!liveRunning||ip!=liveTargetIp||proto!=liveProto)return;
   liveSent++;
   liveWindow.Enqueue(rtt);
   if(liveWindow.Count>LiveWindowSize)liveWindow.Dequeue();
   if(rtt<0){
    liveLost++;liveConsecLoss++;
   }else{
    liveConsecLoss=0;liveOk++;liveSum+=rtt;
    if(rtt<liveMin)liveMin=rtt;
    if(rtt>liveMax)liveMax=rtt;
    if(liveLastRtt>=0){
     double diff=Math.Abs(rtt-liveLastRtt);
     liveJitter+=(diff-liveJitter)/16.0;
     if(diff>liveMaxJitter)liveMaxJitter=diff;
    }
    liveLastRtt=rtt;
   }
   int winTotal=liveWindow.Count,winLost=0;
   foreach(var s in liveWindow)if(s<0)winLost++;
   double winLossPct=winTotal>0?100.0*winLost/winTotal:0;
   double totalLossPct=liveSent>0?100.0*liveLost/liveSent:0;
   double avg=liveOk>0?(double)liveSum/liveOk:0;
   liveLatency.Text=rtt>=0?rtt+" ms":"Lost";
   liveLatency.Foreground=rtt<0?Brushes.LightSalmon:rtt>120?Brushes.Khaki:Brushes.Aquamarine;
   liveLatencySub.Text=liveOk>0?"avg "+Math.Round(avg)+"  min "+liveMin:"no replies yet";
   liveJitterText.Text=liveOk>1?liveJitter.ToString("F1")+" ms":"-- ms";
   liveJitterText.Foreground=liveJitter>25?Brushes.LightSalmon:liveJitter>10?Brushes.Khaki:Brushes.Aquamarine;
   liveJitterSub.Text=liveOk>1?"peak "+liveMaxJitter.ToString("F0")+" ms":"waiting...";
   liveLoss.Text=winLossPct.ToString("F1")+"%";
   liveLoss.Foreground=winLossPct>=5?Brushes.LightSalmon:winLossPct>0?Brushes.Khaki:Brushes.Aquamarine;
   liveLossSub.Text=liveLost+" / "+liveSent+" lost";
   if(winLossPct>=5||liveJitter>=25){monitorStatus.Text="Poor";monitorStatus.Foreground=Brushes.LightSalmon;}
   else if(winLossPct>0||liveJitter>=10||(rtt>=0&&rtt>100)){monitorStatus.Text="Fair";monitorStatus.Foreground=Brushes.Khaki;}
   else{monitorStatus.Text="Good";monitorStatus.Foreground=Brushes.Aquamarine;}
   liveInfo.Text=proto+" -> "+ip+(proto=="UDP"?":53":proto=="TCP"?":443":"")+"  /  "+(child==null?"PC off":"PC on")+"  /  max "+liveMax+" ms  /  total loss "+totalLossPct.ToString("F1")+"%";
   if(++liveLogCount>=10||liveConsecLoss==2){
    liveLogCount=0;
    Log(String.Format("Live {0} {1} ({2})  rtt {3}  avg {4:F0} ms  jitter {5:F1} ms  winLoss {6:F1}%  lost {7}/{8}",
     proto,ip,child==null?"PC off":"PC on",rtt>=0?rtt+"ms":"LOST",avg,liveJitter,winLossPct,liveLost,liveSent));
   }
  }finally{liveProbing=false;}
 }
 void SetupLiveMonitor(){
  liveLatency=Find<TextBlock>("LiveLatency");liveLatencySub=Find<TextBlock>("LiveLatencySub");
  liveJitterText=Find<TextBlock>("LiveJitter");liveJitterSub=Find<TextBlock>("LiveJitterSub");
  liveLoss=Find<TextBlock>("LiveLoss");liveLossSub=Find<TextBlock>("LiveLossSub");
  liveInfo=Find<TextBlock>("LiveInfo");monitorStatus=Find<TextBlock>("MonitorStatus");
  liveToggle=Find<Button>("LiveToggle");liveReset=Find<Button>("LiveReset");
  protoUdp=Find<Button>("ProtoUdp");protoIcmp=Find<Button>("ProtoIcmp");protoTcp=Find<Button>("ProtoTcp");
  protoUdp.Click+=delegate{SelectProto("UDP");};
  protoIcmp.Click+=delegate{SelectProto("ICMP");};
  protoTcp.Click+=delegate{SelectProto("TCP");};
  liveToggle.Click+=delegate{ToggleLiveMonitor();};
  liveReset.Click+=delegate{ResetLiveStats();};
  liveTimer.Interval=TimeSpan.FromSeconds(1);
  liveTimer.Tick+=async delegate{await LiveTick();};
 }
 async Task RunPing(){
 ping.IsEnabled=target.IsEnabled=false;result.Text="Testing...";
 try{
  IPAddress ip=await ResolveTargetAsync(target.Text);
  long total=0,prev=-1;double jitterSum=0;int ok=0,jitterCount=0;
  using(var probe=new Ping()){
   for(int i=0;i<3;i++){
    var reply=await probe.SendPingAsync(ip,1500);
    if(reply.Status==IPStatus.Success){
     total+=reply.RoundtripTime;
     if(prev>=0){jitterSum+=Math.Abs(reply.RoundtripTime-prev);jitterCount++;}
     prev=reply.RoundtripTime;ok++;
    }
    if(i<2)await Task.Delay(200);
   }}
  string jText=jitterCount>0?(jitterSum/jitterCount).ToString("F1")+" ms":"--";
  result.Text=ok>0?Math.Round((double)total/ok)+" ms avg":"No reply";
  info.Text=ip+"   /   "+ok+" of 3 replies   /   jitter "+jText+"   /   "+Math.Round(100.0*(3-ok)/3)+"% loss"+(ok==0?" (ICMP may be blocked)":"");
 }catch(Exception ex){result.Text="Unavailable";info.Text=ex.Message;}
 finally{ping.IsEnabled=target.IsEnabled=true;}
 }
 PanelApp(){
 using(var stream=Resource("ui"))w=(Window)XamlReader.Load(stream);
 var loop=Find<CheckBox>("LoopEnabled");
 loop.Checked+=delegate{Find<StackPanel>("LoopFields").Visibility=Visibility.Visible;};
 loop.Unchecked+=delegate{Find<StackPanel>("LoopFields").Visibility=Visibility.Collapsed;};
 string loopFile=Path.Combine(storage,"local-ws.txt");
 if(!selftest && File.Exists(loopFile)){
     string host=File.ReadAllText(loopFile).Trim();
     if(ValidLoopHost(host)){Find<TextBox>("LoopHost").Text=host;loop.IsChecked=true;}
 }
 domain=Find<TextBox>("Domain");target=Find<TextBox>("Target");toggle=Find<Button>("Toggle");reset=Find<Button>("Reset");ping=Find<Button>("Ping");
 state=Find<TextBlock>("State");detail=Find<TextBlock>("Detail");info=Find<TextBlock>("Info");result=Find<TextBlock>("Result");
 if(!selftest&&File.Exists(setting)){string s=File.ReadAllText(setting).Trim();if(Valid(s))domain.Text=s;}
 using(var stream=Resource("logo")){var bmp=new System.Windows.Media.Imaging.BitmapImage();bmp.BeginInit();bmp.CacheOption=System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;bmp.StreamSource=stream;bmp.DecodePixelWidth=112;bmp.EndInit();Find<Image>("Logo").Source=bmp;w.Icon=bmp;}
 Find<TextBlock>("VersionLabel").Text="v"+Release;var update=Find<Button>("Update");SetupReleaseMenu(update);ThemeTitle(w);SetupPhone();SetupLiveMonitor();SetupNavigation();SetupManual();w.MaxHeight=SystemParameters.WorkArea.Height;
 if(File.Exists(CdnFile)){
     try{cdn=LoadProfile();}
     catch{throw new Exception("Cannot read saved CDN settings. Restore or move cdn.dat in the Nivaro settings folder.");}
 }
 ShowMode();
 Find<Button>("Mode").Click+=delegate{EditMode();};
 reset.Click+=delegate{domain.Clear();if(!selftest&&File.Exists(setting))File.Delete(setting);};
 ping.Click+=async delegate{await RunPing();};
 toggle.Click+=delegate{ToggleRoute(false);};
 timer.Interval=TimeSpan.FromMilliseconds(500);timer.Tick+=delegate{Tick();};
 if(!selftest){
     Log("Nivaro opened");timer.Start();
     NivaroUpdate.Record("Running v"+Release);
     w.Loaded+=delegate{
         var args=Environment.GetCommandLineArgs();
         Guid token;
         if(args.Length==3 && args[1]=="--updated" && Guid.TryParseExact(args[2],"N",out token)){
             try{using(var signal=System.Threading.EventWaitHandle.OpenExisting(NivaroUpdate.EventName(args[2])+"Ready"))signal.Set();}
             catch(System.Threading.WaitHandleCannotBeOpenedException){}
         }else GithubUpdate(background:true);
     };
 }
 w.Closing+=delegate{
     closing=true;
     if(ready!=null&&!handedOff)NivaroUpdate.Cleanup(ready.Folder);
     Stop();Log("Nivaro closed");
 };
 if(OtherEngine())Status("Another tunnel is active","Stop the earlier version or disconnect the other tunnel before starting Nivaro.",false);
 }
 [STAThread] static int Main(string[] args){
 bool test=args.Contains("--check");selftest=test;if(test){storage=Path.Combine(Path.GetTempPath(),"NivaroTest"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(storage);logfile=Path.Combine(storage,"test.log");}
 try{
 if(!test&&!new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator)){
 Process.Start(new ProcessStartInfo(Assembly.GetExecutingAssembly().Location){Verb="runas",UseShellExecute=true});return 0;}
 var app=new Application();var panel=new PanelApp();
 if(test){
 if(panel.domain.Text!=""||panel.target.Text!="")throw new Exception("Fresh fields must be blank");
 var handle=new System.Windows.Interop.WindowInteropHelper(panel.w).EnsureHandle();
 Check("speedtest.net");
 Check("example.org","local.example");
 Check("example.org","local.example.1.127.1.1");
 Check("example.org","local.example.1.127.1.1.");
 foreach(string invalid in new[]{"","bad..host","localhost:80","bad.host..","a.b\r\nX-Test: 1","https://a.b","a.b/path",new string('a',64)+".test"})
     if(ValidLoopHost(invalid))throw new Exception("Invalid local Host accepted");
 var tempKeys=KeyPair().Concat(KeyPair()).ToArray();if(panel.devices.Count!=1||!panel.selected.monitor)throw new Exception("Initial phone state");
 foreach(int id in new[]{0,4,244,MaxCount-1}){var testPhone=new Device{id=id};Validate(tempKeys,"speedtest.net",testPhone);testPhone.monitor=true;Validate(tempKeys,"speedtest.net",testPhone);}
  if(DomainFrom("router: sniffed protocol: tls, domain: hello.example.org")!="hello.example.org"||DomainFrom("router: sniffed protocol: http, domain: example.org/private")!=null)throw new Exception("Domain parser failed");
 SaveProfile(new CdnProfile{Enabled=true,Server="edge.example.org",Host="edge.example.org",Port=443,Id=Guid.NewGuid().ToString(),Path="/test"});
 cdn=LoadProfile();
 panel.ShowMode();
 CheckLink();
 panel.vpnPageActive=true;
 panel.child=Process.GetCurrentProcess();
 panel.DrawControls();
 if(panel.toggle.IsEnabled || (string)panel.Find<Button>("VpnToggle").Tag!="stop")throw new Exception("VPN control state");
 panel.vpnPageActive=false;
 panel.DrawControls();
 if(panel.Find<Button>("VpnToggle").IsEnabled || (string)panel.toggle.Tag!="stop")throw new Exception("Proxy control state");
 panel.child.Dispose();panel.child=null;panel.DrawControls();
 panel.Find<Button>("PingNav").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 if(panel.Find<StackPanel>("PingPage").Visibility!=Visibility.Visible||panel.Find<StackPanel>("VpnPage").Visibility!=Visibility.Collapsed)throw new Exception("Ping navigation failed");
 panel.Navigate("Vpn");panel.Navigate("Phones");panel.Navigate("Quality");panel.Navigate("Proxy");panel.EditMode();
 Check(cdn.Host);
 Validate(tempKeys,cdn.Host,panel.selected);
 cdn.Server="192.0.2.1";
 Check(cdn.Host);
 Validate(tempKeys,cdn.Host,new Device{id=2,monitor=false});
 cdn=new CdnProfile{Server="proxy.example.org",Host="proxy.example.org",Port=443,Https=true,Enabled=true};
 Check(cdn.Host);
 panel.EditMode();
 cdn.Username="test";cdn.Password="test";
 SaveProfile(cdn);cdn=LoadProfile();
 Check(cdn.Host);
 Validate(tempKeys,cdn.Host,panel.selected);
 cdn.Server="192.0.2.1";
 Validate(tempKeys,cdn.Host,new Device{id=2,monitor=false});
 var previous=cdn;
 var extra=ParseLink("trojan://demo%40key@edge.example.org:443?security=tls&type=ws&path=%2Fws");
 extra.Name="Sample";
 extra.Saved=new[]{previous.CopyEntry(),extra.CopyEntry()};
 extra.Selected=1;
 SaveProfile(extra);
 cdn=LoadProfile();
 if(cdn.Saved.Length!=2 || !cdn.Trojan || cdn.Id!="demo@key")throw new Exception("Profile test failed");
 Check(cdn.Host);
 Validate(tempKeys,cdn.Host,panel.selected);
 panel.EditMode();
 var beforeManual=cdn;
 foreach(var type in ManualTypes){
 var sample=new System.Collections.Generic.Dictionary<string,string>{
 {"Protocol",type},{"Server","edge.example.org"},{"Port","443"},{"UUID",Guid.NewGuid().ToString()},
 {"Username","demo"},{"Password",type=="Shadowsocks2022"?Convert.ToBase64String(new byte[16]):"demo"},
 {"Cipher",type=="Shadowsocks2022"?"2022-blake3-aes-128-gcm":"aes-256-gcm"},
 {"Local address (CIDR)","10.44.0.2/32"},{"Private key",tempKeys[0]},{"Peer public key",tempKeys[3]},
 {"Server host key","ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAI"+new string('A',43)}};
 try{
 cdn=ManualProfile(sample);
 var shared=ShareText(cdn);
 var restored=ReadShare(shared);
 if(restored.Protocol!=cdn.Protocol || ShareText(restored)!=shared)throw new Exception("Share import mismatch");
 cdn.Saved=new[]{cdn.CopyEntry()};
 SaveProfile(cdn);
 cdn=LoadProfile();
 if(cdn.Saved[0].Protocol!=type)throw new Exception("Saved protocol mismatch");
 Check(cdn.Host);
 Validate(tempKeys,cdn.Host,panel.selected);
 }catch(Exception e){throw new Exception(type+" failed",e);}
 }
 cdn=beforeManual;
 panel.ManualEditor("WireGuard");
 panel.child=Process.GetCurrentProcess();
 var initialCount=panel.Profiles().Count;
 var sampleLink="vless://"+Guid.NewGuid().ToString()+"@edge.example.org:443?type=WS&security=TLS&headerType=none&insecure=0#Test";
 panel.ImportServers(false,Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(sampleLink)));
 panel.ImportServers(false,sampleLink);
 if(args.Contains("--google-test")){
 var ok=GoogleProbe(new CdnProfile());
 var bad=GoogleProbe(ManualProfile(new System.Collections.Generic.Dictionary<string,string>{{"Protocol","SOCKS5"},{"Server","127.0.0.1"},{"Port","1"}}));
 panel.Find<Button>("CloudPreset").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 panel.Find<Button>("SaveProbe").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 if(File.ReadAllText(ProbePath)!=CloudProbe||panel.savedProbe!=CloudProbe)throw new Exception("Ping URL not saved");
 panel.Find<TextBox>("ProbeUrl").Text="file:///invalid";
 panel.Find<Button>("SaveProbe").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 if(File.ReadAllText(ProbePath)!=CloudProbe)throw new Exception("Invalid URL overwrote saved URL");
 File.Delete(ProbePath);
 panel.Find<Button>("CloudPreset").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 var cloud=GoogleProbe(new CdnProfile(),panel.Find<TextBox>("ProbeUrl").Text);
 panel.Find<Button>("GooglePreset").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 if(panel.Find<TextBox>("ProbeUrl").Text!=DefaultProbe)throw new Exception("Google preset failed");
 File.WriteAllText("dns-test.txt",ok+" / "+bad+" / "+cloud);
 }
 var countBefore=panel.Profiles().Count;
 if(countBefore!=initialCount+1 || LoadProfile().Server!=beforeManual.Server)throw new Exception("Active import failed");
 panel.ManualEditor("SOCKS5");
 panel.child=null;
 panel.Find<Button>("ProxyProbe").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 if(panel.Find<TextBlock>("ProxyProbeResult").Text!="Start proxy first")throw new Exception("Stopped proxy test");

 var persisted=LoadProfile();
 if(persisted.Saved.Length!=countBefore+1 || persisted.Saved.Last().Name!="Save test" || persisted.Server!=beforeManual.Server || panel.Find<StackPanel>("Servers").Children.Count!=countBefore+1)throw new Exception("Manual save failed");
 cdn=beforeManual;
 cdn.Enabled=false;
 SaveProfile(cdn);
 if(LoadProfile().Enabled)throw new Exception("Mode persistence failed");
 File.Delete(CdnFile);
 panel.ShowMode();
 var fake=Enumerable.Repeat(new string('A',43)+"=",4).ToArray();
 var example=Client(fake,"192.168.1.222"); File.WriteAllText("dummy.txt",example);
 File.WriteAllText("matrix.txt",new PairCode(example).Matrix());if(Valid("https://bad.test"))throw new Exception("Validation failed");
 panel.ListVersions("[{\"tag_name\":\"v0.8.5\",\"assets\":[{\"name\":\"Nivaro-0.8.5.zip\"}]},{\"tag_name\":\"v0.8.1\",\"assets\":[]}]");
 if(panel.versions.Children.Count!=2||!panel.versions.Children[0].IsEnabled||panel.versions.Children[1].IsEnabled)throw new Exception("Version list failed");
 panel.expand.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 if(panel.large==null||!panel.expanded.IsVisible||panel.w.FindName("Activity")!=null)throw new Exception("Phone log popup failed");
 panel.expanded.Close();
 if(panel.large!=null)throw new Exception("Log cleanup failed");
 var element=(FrameworkElement)panel.w.Content; panel.w.Content=null; var surface=new System.Windows.Controls.Border{Child=element,Background=panel.w.Background}; surface.Resources=panel.w.Resources;TextBlock.SetForeground(surface,Brushes.White);TextBlock.SetFontSize(surface,14); surface.Measure(new Size(740,525));surface.Arrange(new Rect(0,0,740,525));surface.UpdateLayout();
 var b=new System.Windows.Media.Imaging.RenderTargetBitmap(740,525,96,96,PixelFormats.Pbgra32);
 b.Render(surface);var png=new System.Windows.Media.Imaging.PngBitmapEncoder();png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b));
 using(var file=File.Create("preview.png"))png.Save(file);
 for(int n=0;n<5;n++)panel.addButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 if(panel.devices.Count!=6||panel.selected.id!=5||panel.devices.Any(x=>!x.monitor))throw new Exception("Adding phones failed");
 panel.devices[0].wanted=true;
 panel.allPhones.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 if(panel.pending.Count!=5)throw new Exception("Queue selection");
 int started=0;
 while(panel.pending.Count>0)panel.StartNext(x=>{if(x.id==2)throw new Exception("Simulated busy port");started++;x.wanted=true;});
 if(started!=4||panel.failed!=1||panel.devices[2].wanted||!panel.devices[0].wanted)throw new Exception("Bulk isolation");
 panel.allPhones.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 panel.StartNext(x=>x.wanted=true);
 if(panel.allPhones.IsEnabled||panel.devices.Any(x=>!x.wanted))throw new Exception("Bulk retry failed");
 panel.disableAll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 if(panel.devices.Any(x=>x.wanted)||panel.disableAll.IsEnabled||!panel.allPhones.IsEnabled)throw new Exception("Disable all failed");
 panel.allPhones.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 panel.disableAll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
 if(panel.pending.Count!=0)throw new Exception("Queue cancellation failed");
 panel.Paint();
 panel.Rename(panel.devices[1],"Test device");
 if(ReadNames()[1]!="Test device"||panel.devices[1].port!="51821")throw new Exception("Name persistence failed");
 var trial=panel.devices[1];trial.hostIP="192.168.1.222";var old=Client(GetKeys(trial),panel.FixedIP(trial),trial.id);var reopened=new Device{id=1,hostIP="192.168.1.55"};if(Client(GetKeys(reopened),panel.FixedIP(reopened),1)!=old)throw new Exception("QR persistence failed");var keep=panel.devices[3];panel.RemovePhone(panel.devices[1]);if(ReadNames().ContainsKey(1)||File.Exists(trial.vault)||File.Exists(trial.vault+".endpoint"))throw new Exception("Revoke failed");if(keep.id!=3||panel.devices[2]!=keep)throw new Exception("Phone identity changed");
 panel.addButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));if(panel.selected.id!=1)throw new Exception("Slot reuse failed");
 foreach(bool vpnCase in new[]{true,false}){
 panel.selected.wanted=true;
 var stopVpn=panel.Find<Button>(vpnCase?"StopPcVpn":"ProxyStopPc");
 var mock=new ProcessStartInfo(Path.Combine(Environment.SystemDirectory,"ping.exe"),"-n 30 127.0.0.1"){UseShellExecute=false,CreateNoWindow=true};
 using(var phoneProc=Process.Start(mock))
 using(var pcProc=Process.Start(mock)){
     try{
         panel.selected.wg=Process.GetProcessById(phoneProc.Id);
         panel.vpnPageActive=vpnCase;panel.child=Process.GetProcessById(pcProc.Id);panel.DrawControls();
         if(stopVpn.Visibility!=Visibility.Visible)throw new Exception("Missing PC VPN stop");
         stopVpn.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
         if(!pcProc.WaitForExit(3000)||panel.child!=null||!panel.selected.wanted||panel.selected.wg.Id!=phoneProc.Id||phoneProc.HasExited||stopVpn.Visibility!=Visibility.Collapsed||panel.Find<Button>("VpnToggle").Visibility!=Visibility.Visible)throw new Exception("PC-only stop failed");
         var stopAll=panel.Find<Button>(vpnCase?"StopEverything":"ProxyStopAll");
         if(stopAll.Visibility!=Visibility.Visible)throw new Exception("Missing phones-only stop all");
         using(var secondPc=Process.Start(mock)){
             try{
                 panel.child=Process.GetProcessById(secondPc.Id);
                 panel.pending.Enqueue(panel.devices[1]);panel.DrawControls();
                 stopAll.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                 if(!phoneProc.WaitForExit(3000)||!secondPc.WaitForExit(3000)||panel.child!=null||panel.pending.Count!=0||panel.devices.Any(d=>d.wanted||d.wg!=null)||stopAll.Visibility!=Visibility.Collapsed)throw new Exception("Stop all failed");
             }finally{if(!secondPc.HasExited)secondPc.Kill();}
         }
     }finally{
         panel.selected.wg=null;panel.vpnPageActive=false;
         if(!phoneProc.HasExited)phoneProc.Kill();
         if(!pcProc.HasExited)pcProc.Kill();
     }
 }
 }
 panel.selected.monitor=false;panel.DisablePhone(panel.selected,"Off");panel.chooser.SelectedIndex=0;
 if(!panel.selected.monitor||panel.devices[5].monitor)throw new Exception("Per-phone controls failed");
 panel.target.Text="";panel.w.Dispatcher.InvokeAsync(async delegate{await panel.RunPing();Log(await Probe());if(!File.ReadAllText(logfile).Contains("Internet TCP"))throw new Exception("Log test failed");File.Delete(logfile);File.Delete(NamesPath);Directory.Delete(storage);File.WriteAllText("check.txt",panel.state.Text+" "+panel.result.Text+" "+panel.info.Text);app.Shutdown();});
 app.Run();return 0;}
 return app.Run(panel.w);
 }catch(Exception e){if(test)File.WriteAllText("check.txt",e.ToString());else MessageBox.Show(e.Message,"Nivaro");return 1;}
 }
}
