using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Threading.Tasks;
using System.Net.Sockets;
using System.Diagnostics;
using System.Collections.Generic;

partial class PanelApp {
    List<CdnProfile> Profiles(){
        return (cdn.Saved??(String.IsNullOrEmpty(cdn.Server)?new CdnProfile[0]:new[]{cdn.CopyEntry()})).ToList();
    }
    bool CanSwitch(){
        if(child==null && pending.Count==0 && !devices.Any(d=>d.wanted))return true;
        MessageBox.Show("Stop the PC and disable phones before changing connections.","Nivaro");
        return false;
    }
    void SelectMode(int index){
        if(!CanSwitch())return;
        try{
            var list=Profiles();
            var next=index<0?new CdnProfile():list[index].CopyEntry();
            if(index>=0)next.Validate();
            next.Saved=list.ToArray();
            next.Selected=index;
            SaveProfile(next);
            ShowMode();
            Navigate(index<0?"Proxy":"Vpn");
        }catch(Exception e){MessageBox.Show(e.Message,"Nivaro");}
    }
    void Navigate(string page){
        foreach(var id in new[]{"Proxy","Vpn","Phones","Quality","Ping"}){
            var active=id==page;
            Find<StackPanel>(id+"Page").Visibility=active?Visibility.Visible:Visibility.Collapsed;
            var b=Find<Button>(id+"Nav");
            b.Background=active?Brushes.MediumAquamarine:Brushes.Transparent;
            b.Foreground=active?Brushes.MidnightBlue:Brushes.LightSteelBlue;
        }
        Find<ScrollViewer>("Pages").ScrollToTop();
        if(page=="Vpn")RefreshServers();
    }
    static string ShareText(CdnProfile p){
        p.Validate();
        if(p.Https || (p.Kind!=null && p.Kind!=PlainWs)){
            var fields=new Dictionary<string,string>{{"Protocol",p.Protocol},{"Name",p.Name??""},
                {"Server",p.Server},{"Port",p.Port.ToString()}};
            if(p.Https){
                fields["TLS hostname"]=p.Host;fields["Username"]=p.Username??"";fields["Password"]=p.Password??"";
            }else foreach(string key in Keys(p.Kind))fields[key]=Value(p.Options,key);
            return serializer.Serialize(fields);
        }
        bool plain=p.Kind==PlainWs;
        return (p.Trojan?"trojan://":"vless://")+Uri.EscapeDataString(p.Id)+"@"+p.Server+":"+p.Port+
            "/?type=ws"+(p.Trojan?"":"&encryption=none")+(plain?"&security=none":"&security=tls&sni="+Uri.EscapeDataString(p.Host))+
            "&host="+Uri.EscapeDataString(p.EffectiveWsHost())+"&path="+Uri.EscapeDataString(p.Path)+"#"+Uri.EscapeDataString(p.Name??"");
    }
    static CdnProfile ReadShare(string text){
        if(!text.StartsWith("{"))return ParseLink(text);
        return ManualProfile(serializer.Deserialize<Dictionary<string,string>>(text));
    }
    void ShareServer(CdnProfile p){
        var status=Find<TextBlock>("ServerInfo");
        try{
            string value=ShareText(p);
            string format=value.StartsWith("{")?"Nivaro JSON":"VPN link";
            if(MessageBox.Show(w,"Copy "+format+" for "+p.Label+"?\n\nIt contains access credentials and may be saved in clipboard history. Only share it with a trusted device.",
                "Share VPN",MessageBoxButton.YesNo,MessageBoxImage.Warning,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            Clipboard.SetText(value);
            status.Text=format+" copied. On the other device, choose Import from clipboard.";
        }catch(Exception){status.Text="Could not copy this profile. Check the settings and try again.";}
    }
    void RefreshServers(){
        var list=Find<StackPanel>("Servers");
        list.Children.Clear();
        var data=Profiles();
        for(int i=0;i<data.Count;i++){
            int index=i;
            var p=data[i];
            var row=new DockPanel{Margin=new Thickness(0,5,0,5)};
            var use=new Button{Content=UsingCdn&&cdn.Selected==i?"Selected":"Use",MinWidth=80,VerticalAlignment=VerticalAlignment.Center};
            use.Click+=delegate{SelectMode(index);};
            DockPanel.SetDock(use,Dock.Right);
            row.Children.Add(use);
            if(p.Kind!=null){
                var edit=new Button{Content="Edit",Margin=new Thickness(0,0,6,0),VerticalAlignment=VerticalAlignment.Center};
                edit.Click+=delegate{ManualEditor(p.Kind,index);};
                DockPanel.SetDock(edit,Dock.Right);
                row.Children.Add(edit);
            }
            var share=new Button{Content="Share",ToolTip="Copy this VPN profile",Margin=new Thickness(0,0,6,0),VerticalAlignment=VerticalAlignment.Center,Background=Brushes.LightSteelBlue};
            share.Click+=delegate{ShareServer(p);};
            DockPanel.SetDock(share,Dock.Right);
            row.Children.Add(share);
            var label=new StackPanel{Margin=new Thickness(0,0,10,0)};
            label.Children.Add(new TextBlock{Text=p.Label,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
            label.Children.Add(new TextBlock{Text=p.Protocol+"   /   "+p.Server+"  "+p.Port,Foreground=Brushes.LightSteelBlue,TextTrimming=TextTrimming.CharacterEllipsis});

            row.Children.Add(label);
            list.Children.Add(row);
        }
        Find<TextBlock>("ServerInfo").Text=data.Count==0?"Import a link or add a server to get started.":data.Count+" saved   /   Select Use, then press play.";
    }
    void ImportServers(bool file,string testInput=null){
        string reason="";
        try{
            string input;
            if(selftest && testInput!=null)input=testInput;else if(file){
                var open=new Microsoft.Win32.OpenFileDialog{Filter="Text files|*.txt;*.conf|All files|*.*"};
                if(open.ShowDialog()!=true)return;
                if(new FileInfo(open.FileName).Length>1048576)throw new Exception("Choose a file smaller than 1 MB.");
                input=File.ReadAllText(open.FileName);
            }else input=Clipboard.GetText();
            if(input.Length>1048576)throw new Exception("Paste less than 1 MB.");
            input=input.Trim().TrimStart('\uFEFF','\u200B');
            if(!input.Contains("://")){
                var encoded=String.Concat(input.Where(c=>!Char.IsWhiteSpace(c))).Replace('-','+').Replace('_','/');
                try{
                    var decoded=System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(encoded.PadRight((encoded.Length+3)/4*4,'=')));
                    if(decoded.Contains("://"))input=decoded;
                }catch(FormatException){}
            }
            var list=Profiles();
            int added=0,skipped=0;
            foreach(string item in input.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
                if(String.IsNullOrWhiteSpace(item))continue;
                if(list.Count>=200){skipped++;continue;}
                CdnProfile p;
                try{p=ReadShare(item.Trim().Trim('\u200B','\uFEFF','"'));}catch(Exception e){if(reason=="")reason=e is FormatException?e.Message:"Check the server, port and credentials.";skipped++;continue;}
                if(list.Any(x=>x.Protocol==p.Protocol && (p.Kind!=null && p.Kind!=PlainWs || p.Https ? ShareText(x)==ShareText(p) : x.Id==p.Id && x.Server==p.Server && x.Port==p.Port && (p.Kind==PlainWs || x.Host==p.Host) && x.EffectiveWsHost()==p.EffectiveWsHost() && x.Path==p.Path))){skipped++;continue;}
                list.Add(p);added++;
            }
            if(added>0){
                var next=serializer.Deserialize<CdnProfile>(serializer.Serialize(cdn));
                next.Saved=list.ToArray();
                if(!UsingCdn)next.Selected=-1;
                SaveProfile(next);
                RefreshServers();
            }
            Find<TextBlock>("ServerInfo").Text=added+" added   /   "+skipped+" skipped. "+(reason!=""?reason:skipped>0?"Check for duplicates or the 200-profile limit.":"");
        }catch(Exception e){MessageBox.Show(e.Message,"Nivaro");}
    }
    const string DefaultProbe="https://8.8.8.8/resolve?name=example.com&type=A";
    const string CloudProbe="https://cp.cloudflare.com/generate_204";
    static string ProbePath {get{return Path.Combine(storage,"ping-url.txt");}}
    static string ProbeAddress(string input){
        string value=input.Trim();
        Uri uri;
        if(value.Length>2048||value.Any(c=>char.IsControl(c)||c=='"'||c=='\\')||
           !Uri.TryCreate(value,UriKind.Absolute,out uri)||(uri.Scheme!="https"&&uri.Scheme!="http")||
           uri.UserInfo.Length>0||uri.Fragment.Length>0||uri.Host.Length==0)
            throw new FormatException("Enter an HTTP or HTTPS URL without credentials or fragments.");
        return uri.AbsoluteUri;
    }
    static string GoogleProbe(CdnProfile profile,string url=DefaultProbe){
        url=ProbeAddress(url);
        bool dns=url==DefaultProbe;
        string label=dns?"Google DNS":new Uri(url).Scheme.ToUpperInvariant();
        string config;
        using(var reader=new StreamReader(Resource("profile"))){
            var doc=(Dictionary<string,object>)serializer.DeserializeObject(ApplyCdn(reader.ReadToEnd(),profile));
            doc.Remove("inbounds");
            config=serializer.Serialize(doc);
        }
        var start=new ProcessStartInfo(engine,"tools fetch -c stdin -o internet \""+url+"\""){
            WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true};
        var sw=Stopwatch.StartNew();
        using(var proc=Process.Start(start)){
            try{
                var response=dns?proc.StandardOutput.ReadToEndAsync():null;
                var drain=dns?null:proc.StandardOutput.BaseStream.CopyToAsync(Stream.Null);
                proc.BeginErrorReadLine();
                using(var input=proc.StandardInput)input.Write(config);
                if(!proc.WaitForExit(10000))return label+" timeout";
                if(proc.ExitCode==0){
                    if(!dns){drain.Wait();return label+"   "+sw.ElapsedMilliseconds+" ms";}
                    foreach(string line in response.Result.Split('\n')){
                        if(!line.TrimStart().StartsWith("{"))continue;
                        var answer=serializer.Deserialize<DnsResult>(line);
                        if(answer.Status==0 && answer.Answer!=null && answer.Answer.Any(a=>a.type==1 && a.name=="example.com."))
                            return "Google DNS   "+sw.ElapsedMilliseconds+" ms";
                    }
                }
                return label+" failed";
            }finally{if(!proc.HasExited)proc.Kill();}
        }
    }
    public class DnsResult { public int? Status {get;set;} public DnsRecord[] Answer {get;set;} }
    public class DnsRecord { public int type {get;set;} public string name {get;set;} }
    async Task PingServers(bool google=false){
        var b=Find<Button>("PingServers");
        var field=Find<TextBox>("ProbeUrl");
        string url=DefaultProbe;
        if(google){
            try{
                url=ProbeAddress(field.Text);
                Directory.CreateDirectory(storage);
                File.WriteAllText(ProbePath,url);
                field.Text=url;
            }catch(Exception ex){
                Find<TextBlock>("PingInfo").Text=ex is FormatException?ex.Message:"Could not save the ping URL.";
                field.Focus();return;
            }
        }
        var data=Profiles();
        if(data.Count==0){Find<TextBlock>("PingInfo").Text="Add a server on the VPN page first.";return;}
        var list=Find<StackPanel>("PingResults");
        list.Children.Clear();
        var info=Find<TextBlock>("PingInfo");
        var title=google?new Uri(url).Host:"TCP";
        info.Text="Testing "+data.Count+" · "+title;
        var rows=data.Select(profile=>{
            var row=new DockPanel();
            var value=new TextBlock{Text="Waiting",Foreground=Brushes.Aquamarine,VerticalAlignment=VerticalAlignment.Center};
            DockPanel.SetDock(value,Dock.Right);row.Children.Add(value);
            var names=new StackPanel{Margin=new Thickness(0,0,10,0)};
            names.Children.Add(new TextBlock{Text=profile.Label,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
            names.Children.Add(new TextBlock{Text=profile.Protocol+"  /  "+profile.Server+":"+profile.Port,FontSize=12,Foreground=Brushes.LightSteelBlue,TextTrimming=TextTrimming.CharacterEllipsis});
            row.Children.Add(names);
            list.Children.Add(new Border{Background=new SolidColorBrush(Color.FromRgb(22,35,54)),CornerRadius=new CornerRadius(12),Padding=new Thickness(14,10,14,10),Margin=new Thickness(0,0,0,6),Child=row});
            return value;
        }).ToArray();
        field.IsEnabled=Find<Button>("GooglePreset").IsEnabled=Find<Button>("CloudPreset").IsEnabled=b.IsEnabled=Find<Button>("GoogleServers").IsEnabled=false;
        try{
            if(google)Verify(engine,"221A7ECB4E3CAA723F77976ED4E085D625F54D776D1425492AEEF4A90CB814D6");
            using(var limit=new System.Threading.SemaphoreSlim(google?3:5)){
                await Task.WhenAll(data.Select(async (p,i)=>{
                    var text=rows[i];
                    if(!google && p.Kind=="WireGuard"){text.Text="UDP endpoint";return;}
                    await limit.WaitAsync();
                    try{
                        text.Text="Testing...";
                        if(google){text.Text=await Task.Run(()=>GoogleProbe(p,url));return;}
                        using(var c=new TcpClient(AddressFamily.InterNetwork)){
                            var sw=Stopwatch.StartNew();
                            var t=c.ConnectAsync(p.Server,p.Port);
                            if(await Task.WhenAny(t,Task.Delay(4000))!=t){text.Text="Timeout";return;}
                            await t;
                            text.Text="TCP   "+sw.ElapsedMilliseconds+" ms";
                        }
                    }catch(Exception){text.Text="Unreachable";}
                    finally{limit.Release();}
                }));
            }
            info.Text="Last test · "+title+" · "+DateTime.Now.ToString("HH:mm:ss");
        }catch(Exception){Find<TextBlock>("PingInfo").Text="Could not run tests. Check the installation.";}
        finally{field.IsEnabled=Find<Button>("GooglePreset").IsEnabled=Find<Button>("CloudPreset").IsEnabled=b.IsEnabled=Find<Button>("GoogleServers").IsEnabled=true;}
    }
    void SetupNavigation(){
        var field=Find<TextBox>("ProbeUrl");
        field.Text=DefaultProbe;
        try{if(File.Exists(ProbePath))field.Text=ProbeAddress(File.ReadAllText(ProbePath));}catch{}
        Find<Button>("GooglePreset").Click+=delegate{field.Text=DefaultProbe;};
        Find<Button>("CloudPreset").Click+=delegate{field.Text=CloudProbe;};
        foreach(var page in new[]{"Proxy","Vpn","Phones","Quality","Ping"}){
            string id=page;
            Find<Button>(id+"Nav").Click+=delegate{Navigate(id);};
        }
        Find<Button>("VpnToggle").Click+=delegate{ToggleRoute(true);};
        Find<Button>("StopPcVpn").Click+=delegate{
            if(child!=null && vpnPageActive)ToggleRoute(true);
        };
        Find<Button>("LocalOnly").Click+=delegate{SelectMode(-1);};
        Find<Button>("ClipboardImport").Click+=delegate{ImportServers(false);};
        Find<Button>("FileImport").Click+=delegate{ImportServers(true);};
        Find<Button>("Manage").Click+=delegate{EditMode();RefreshServers();};
        Find<Button>("GoogleServers").Click+=async delegate{await PingServers(true);};
        Find<Button>("PingServers").Click+=async delegate{await PingServers();};
        Navigate("Proxy");
    }
}
