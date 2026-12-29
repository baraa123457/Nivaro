using System.Diagnostics;
using System.Text.RegularExpressions;
using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Net;
using System.Net.Sockets;
using System.Net.Security;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Map = System.Collections.Generic.Dictionary<string,object>;

partial class PanelApp {
    public class CdnProfile {
        public string Server, Host, Id, Path, WsHost;
        public string EffectiveWsHost() {
            return String.IsNullOrWhiteSpace(WsHost) ? Host : WsHost;
        }
        public int Port;
        public bool Enabled, Https, Trojan;
        public string Name, Kind;
        public System.Collections.Generic.Dictionary<string,string> Options;
        public int Selected;
        public CdnProfile[] Saved;
        [ScriptIgnore] public string Protocol {get{return Kind??(Https?"HTTPS":Trojan?"Trojan":"VLESS");}}
        [ScriptIgnore] public string Label {get{return String.IsNullOrEmpty(Name)?Server:Name;}}
        [ScriptIgnore] public string port {get{return Protocol;}}
        public CdnProfile CopyEntry(){
            var copy=(CdnProfile)MemberwiseClone();
            copy.Saved=null;
            copy.Selected=0;
            copy.Enabled=true;
            return copy;
        }
        public string Username, Password;
        public void Validate() {
            IPAddress ip;
            Guid id;
            if (!Valid(Server) && !(IPAddress.TryParse(Server,out ip) && ip.AddressFamily==AddressFamily.InterNetwork))
                throw new Exception("Enter a server hostname or IPv4 address.");
            if (Kind==null && !Valid(Host)) throw new Exception("Enter the certificate hostname for SNI.");
            if (Port<1 || Port>65535) throw new Exception("Use a port from 1 to 65535.");
            if(Kind!=null){CheckManual(this);return;}
            if (Https) {
                if (String.IsNullOrEmpty(Username)!=String.IsNullOrEmpty(Password))
                    throw new Exception("Enter both credentials or leave both blank.");
                if ((Username??"").Contains(":")) throw new Exception("Username cannot contain a colon.");
                return;
            }
            if (!Valid(EffectiveWsHost())) throw new Exception("Enter a WebSocket hostname without a scheme or path.");
            if(Trojan && String.IsNullOrEmpty(Id)) throw new Exception("Enter a Trojan password.");
            if (!Trojan && (!Guid.TryParseExact(Id,"D",out id) || id==Guid.Empty)) throw new Exception("Enter a valid VLESS UUID.");
            if (!Path.StartsWith("/") || Path.Any(c=>c<=32 || c>=127 || c=='#'))
                throw new Exception("Use a WebSocket path starting with / and no spaces.");
        }
    }
    static CdnProfile cdn=new CdnProfile();
    static bool UsingCdn { get {return cdn.Enabled;} }
    static string CdnFile {get{return Path.Combine(storage,"cdn.dat");}}
    static readonly JavaScriptSerializer serializer=new JavaScriptSerializer();

    static void SaveProfile(CdnProfile profile) {
        Directory.CreateDirectory(storage);
        var bytes=Encoding.UTF8.GetBytes(serializer.Serialize(profile));
        var temp=CdnFile+".tmp";
        File.WriteAllBytes(temp,ProtectedData.Protect(bytes,null,DataProtectionScope.CurrentUser));
        if(File.Exists(CdnFile)) File.Replace(temp,CdnFile,null);
        else File.Move(temp,CdnFile);
        cdn=profile;
    }
    static CdnProfile LoadProfile() {
        var bytes=ProtectedData.Unprotect(File.ReadAllBytes(CdnFile),null,DataProtectionScope.CurrentUser);
        var profile=serializer.Deserialize<CdnProfile>(Encoding.UTF8.GetString(bytes));
        if(profile.Enabled) profile.Validate();
        return profile;
    }
    static string ApplyCdn(string json) {
        return ApplyDnsSettings(ApplyCdn(json,cdn));
    }
    static string ApplyCdn(string json,CdnProfile cdn) {
        if(!cdn.Enabled) return json;
        cdn.Validate();
        var doc=(Map)serializer.DeserializeObject(json);
        var outbound=(Map)((object[])doc["outbounds"])[0];
        if(cdn.Kind!=null)ConfigureManual(doc,outbound,cdn);
        else {
        outbound["type"]=cdn.Https?"http":cdn.Trojan?"trojan":"vless";
        outbound["server"]=cdn.Server;
        outbound["server_port"]=cdn.Port;
        if(cdn.Https) {
            if(!String.IsNullOrEmpty(cdn.Username)){
                outbound["username"]=cdn.Username;
                outbound["password"]=cdn.Password;
            }
        } else outbound[cdn.Trojan?"password":"uuid"]=cdn.Id;
        outbound["tls"]=new {enabled=true,server_name=cdn.Host,alpn=new[]{"http/1.1"}};
        if(!cdn.Https) outbound["transport"]=new {type="ws",path=cdn.Path,headers=new {Host=cdn.EffectiveWsHost()}};
        }
        IPAddress ip;
        if(!IPAddress.TryParse(cdn.Server,out ip)){
            doc["dns"]=new {servers=new[]{new {type="local",tag="bootstrap"}}};
            outbound["domain_resolver"]=new {server="bootstrap",strategy="ipv4_only"};
        }
        var route=(Map)doc["route"];
        route["rules"]=((object[])route["rules"]).Cast<Map>()
            .Where(rule=>rule.ContainsKey("ip_is_private") || (string)rule["action"]=="sniff").ToArray();
        if(cdn.Https || cdn.Kind=="SSH"){
            route["default_domain_resolver"]="bootstrap";
            var resolver=new {type="https",tag="proxied-dns",server="1.1.1.1",
                tls=new {enabled=true,server_name="cloudflare-dns.com"},detour=outbound["tag"]};
            doc["dns"]=new {servers=new object[]{resolver,new {type="local",tag="bootstrap"}},final="proxied-dns"};
            var rules=((Map[])route["rules"]).ToList();
            rules.Insert(0,new Map{{"port",53},{"action","hijack-dns"}});
            rules.Add(new Map{{"network","udp"},{"action","reject"}});
            route["rules"]=rules;
        }
        return serializer.Serialize(doc);
    }
    static bool ValidLoopHost(string host){
        if(String.IsNullOrEmpty(host) || host.Length>253)return false;
        if(host.EndsWith(".",StringComparison.Ordinal))host=host.Substring(0,host.Length-1);
        return host=="localhost" || (host.Contains(".") && host.Split('.').All(label=>
            Regex.IsMatch(label,@"\A[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\z")));
    }
    static string WithLoop(string json,string host,int port){
        if(!ValidLoopHost(host))throw new Exception("Enter a WebSocket Host such as local.example without a URL or port.");
        var doc=(Map)serializer.DeserializeObject(json);
        var ins=(object[])doc["inbounds"];
        ((Map)ins[0])["tag"]="pc-input";
        string id=Guid.NewGuid().ToString();
        doc["inbounds"]=ins.Concat(new object[]{new {type="vless",tag="ws-input",listen="127.0.0.1",listen_port=port,
            users=new[]{new {uuid=id}},transport=new {type="ws",path="/ws"}}}).ToArray();
        doc["outbounds"]=((object[])doc["outbounds"]).Concat(new object[]{new {type="vless",tag="ws-loop",
            server="127.0.0.1",server_port=port,uuid=id,transport=new {type="ws",path="/ws",headers=new {Host=host}}}}).ToArray();
        var route=(Map)doc["route"];
        route["rules"]=new object[]{new {inbound="pc-input",network="tcp",action="route",outbound="ws-loop"}}.Concat((object[])route["rules"]).ToArray();
        return serializer.Serialize(doc);
    }
    static Process LaunchPc(string verb,string name,string loopHost=null) {
        string json;
        using(var reader=new StreamReader(Resource("profile")))
            json=ApplyCdn(reader.ReadToEnd().Replace("$SNI",name));
        if(!UsingCdn && loopHost!=null){
            var listener=new TcpListener(IPAddress.Loopback,0);
            try{
                listener.Start();
                json=WithLoop(json,loopHost,((IPEndPoint)listener.LocalEndpoint).Port);
            }finally{listener.Stop();}
        }
        var start=new ProcessStartInfo(engine,verb+" -c stdin"){
            WorkingDirectory=root,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true};
        var process=Process.Start(start);
        try {
            using(var input=process.StandardInput) input.Write(json);
            return process;
        } catch {
            if(!process.HasExited) process.Kill();
            process.Dispose();
            throw;
        }
    }
    void ShowMode(){
        Find<Button>("LocalOnly").Visibility=UsingCdn?Visibility.Visible:Visibility.Collapsed;
        Find<Button>("Mode").Content="Connection mode";
        Find<TextBlock>("ModeTitle").Text="Local SNI";
        Find<TextBlock>("ModeHint").Text=UsingCdn?"Press play to switch to the local proxy.":"Stop the PC and phones to change this setting.";
        DrawControls();
    }
    static CdnProfile ParseLink(string text) {
        Uri uri;
        if(text.Length>8192 || !Uri.TryCreate(text.Trim(),UriKind.Absolute,out uri)
            || (uri.Scheme!="vless" && uri.Scheme!="trojan") || uri.Host.Length==0 || (uri.AbsolutePath!="/" && uri.AbsolutePath!=""))
            throw new FormatException("Copy one vless:// or trojan:// link from your provider.");
        var options=new System.Collections.Generic.Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        foreach(var part in uri.Query.TrimStart('?').Split('&')){
            if(part.Length==0)continue;
            var pair=part.Split(new[]{'='},2);
            var key=WebUtility.UrlDecode(pair[0]);
            if(pair.Length!=2 || options.ContainsKey(key)) throw new FormatException("Invalid or repeated link parameter.");
            options.Add(key,WebUtility.UrlDecode(pair[1]));
        }
        Func<string,string> get=key=>options.ContainsKey(key)?options[key]:"";
        foreach(var key in new[]{"type","security","encryption","allowInsecure","insecure","headerType"})
            if(options.ContainsKey(key))options[key]=options[key].ToLowerInvariant();
        if(get("headerType")=="none")options.Remove("headerType");
        if(get("insecure")=="false" || get("insecure")=="0")options.Remove("insecure");
        if(get("type")!="ws")throw new FormatException("Unsupported transport. Choose WebSocket (type=ws).");
        bool plain=uri.Scheme=="vless" && get("security")=="none";
        if(plain && new[]{"sni","alpn","fp"}.Any(k=>get(k)!=""))throw new FormatException("TLS options conflict with security=none.");
        if(!plain && get("security")!="tls")throw new FormatException("Choose a TLS link (security=tls).");
        if(
            (get("encryption")!="" && get("encryption")!="none") || (get("flow")!="" && get("flow")!="none"))
            throw new FormatException("Choose a WebSocket link without flow or extra encryption.");
        if(options.Keys.Any(k=>!new[]{"type","security","encryption","flow","host","sni","path","alpn","allowInsecure","fp"}.Contains(k,StringComparer.OrdinalIgnoreCase))
            || (get("alpn")!="" && !get("alpn").Split(',').Contains("http/1.1"))
            || (get("allowInsecure")!="" && get("allowInsecure")!="0" && get("allowInsecure")!="false"))
            throw new FormatException("Unsupported options. Use a standard WebSocket TLS link with certificate verification.");
        var host=get("host").ToLowerInvariant();
        var sni=get("sni").ToLowerInvariant();
        var profile=new CdnProfile{
            Enabled=true, Server=uri.Host.ToLowerInvariant(),Port=uri.Port<0?443:uri.Port,
            WsHost=host,Host=sni!=""?sni:host!=""?host:uri.Host.ToLowerInvariant(),
            Trojan=uri.Scheme=="trojan",Id=Uri.UnescapeDataString(uri.UserInfo),
            Name=Uri.UnescapeDataString(uri.Fragment.TrimStart('#')),Path=get("path")==""?"/":get("path")
        };
        if(plain)return ManualProfile(new System.Collections.Generic.Dictionary<string,string>{
            {"Protocol",PlainWs},{"Name",profile.Name},{"Server",profile.Server},{"Port",profile.Port.ToString()},
            {"UUID",profile.Id},{"WebSocket Host",host},{"WebSocket path",profile.Path}});
        try{profile.Validate();}catch(Exception e){throw new FormatException(e.Message);}
        return profile;
    }
    static void CheckLink(){
        string link="vless://"+Guid.NewGuid().ToString()+"@192.0.2.1:8443?type=ws&security=tls&host=edge.example.org&path=%2Fa%3Fb%3D1#Demo";
        var p=ParseLink(link);
        if(p.Port!=8443 || p.Host!="edge.example.org" || p.Path!="/a?b=1")throw new Exception("Import test failed");
        var original=cdn;
        try{
            cdn=ParseLink("vless://"+Guid.NewGuid()+"@server.example.org:2086/?encryption=none&flow=none&security=none&type=ws&host=host.example.org&headerType=none&path=%2fws#Demo");
            Check(cdn.Host);
            using(var reader=new StreamReader(Resource("profile"))){
                var doc=(Map)serializer.DeserializeObject(ApplyCdn(reader.ReadToEnd()));
                var ob=(Map)((object[])doc["outbounds"])[0];
                var ws=(Map)ob["transport"];
                if(ob.ContainsKey("tls") || (string)ob["type"]!="vless" || (int)ob["server_port"]!=2086 || (string)ws["path"]!="/ws" || (string)((Map)ws["headers"])["Host"]!="host.example.org")throw new Exception("Plain WS import failed");
            }
        }finally{cdn=original;}
        var split=ParseLink(link.Replace("host=","sni=other.example.org&host="));
        if(split.Host!="other.example.org" || split.EffectiveWsHost()!="edge.example.org")
            throw new Exception("Separate SNI and Host import failed");
        if(new CdnProfile{Host="old.example.org"}.EffectiveWsHost()!="old.example.org")
            throw new Exception("Legacy profile failed");
        SaveProfile(split);
        cdn=LoadProfile();
        using(var reader=new StreamReader(Resource("profile"))){
            var config=(Map)serializer.DeserializeObject(ApplyCdn(reader.ReadToEnd()));
            var outbound=(Map)((object[])config["outbounds"])[0];
            var headers=(Map)((Map)outbound["transport"])["headers"];
            if((string)headers["Host"]!=split.WsHost || (string)((Map)outbound["tls"])["server_name"]!=split.Host)
                throw new Exception("Separate outbound hostnames failed");
        }
        foreach(string bad in new[]{link.Replace("tls","unknown"),link.Replace("ws","tcp")}){
            try{ParseLink(bad);}catch(FormatException){continue;}
            throw new Exception("Invalid link accepted");
        }
    }
    static void TestConnect(Stream tls,CdnProfile p){
        string request="CONNECT example.com:443 HTTP/1.1\r\nHost: example.com:443\r\n";
        if(!String.IsNullOrEmpty(p.Username))
            request+="Proxy-Authorization: Basic "+Convert.ToBase64String(Encoding.UTF8.GetBytes(p.Username+":"+p.Password))+"\r\n";
        byte[] bytes=Encoding.ASCII.GetBytes(request+"\r\n");
        tls.Write(bytes,0,bytes.Length);
        var line=new StringBuilder();
        while(line.Length<512){
            int c=tls.ReadByte();
            if(c<0)throw new IOException("Proxy closed the connection.");
            if(c==10)break;
            line.Append((char)c);
        }
        var status=line.ToString().Split(' ');
        if(status.Length<2 || !status[0].StartsWith("HTTP/"))throw new IOException("Invalid proxy response.");
        if(status[1]=="407")throw new IOException("Proxy authentication failed. Check username and password.");
        if(status[1]!="200")throw new IOException("CONNECT failed. HTTP "+status[1]);
    }
    void EditMode(){
        if(child!=null || pending.Count!=0 || devices.Any(d=>d.wanted)){
            MessageBox.Show("Stop the PC proxy and disable all phones before changing mode.","Nivaro");
            return;
        }
        var dialog=new Window{Owner=w,Title="Nivaro   /   Connection mode",Icon=w.Icon,
            Width=470,SizeToContent=SizeToContent.Height,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=w.Background,Foreground=w.Foreground,Resources=w.Resources};
        var body=new StackPanel{Margin=new Thickness(22)};
        dialog.MaxHeight=SystemParameters.WorkArea.Height-12;
        dialog.Content=new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        var local=new RadioButton{Content="Local",Foreground=w.Foreground,IsChecked=!UsingCdn};
        var remote=new RadioButton{Content="VLESS",Foreground=w.Foreground,
            Margin=new Thickness(18,0,0,0),IsChecked=UsingCdn&&!cdn.Https&&!cdn.Trojan};
        var https=new RadioButton{Content="HTTPS proxy",Foreground=w.Foreground,
            Margin=new Thickness(18,0,0,0),IsChecked=UsingCdn&&cdn.Https};
        var trojan=new RadioButton{Content="Trojan",Foreground=w.Foreground,
            Margin=new Thickness(18,0,0,0),IsChecked=UsingCdn&&cdn.Trojan};
        var modes=new StackPanel{Orientation=Orientation.Horizontal};
        modes.Children.Add(local);modes.Children.Add(remote);modes.Children.Add(trojan);modes.Children.Add(https);body.Children.Add(modes);
        var fields=new StackPanel();
        body.Children.Add(fields);
        Func<string,string,TextBox> field=(title,value)=>{
            fields.Children.Add(new TextBlock{Text=title,Margin=new Thickness(0,12,0,4)});
            var input=new TextBox{Text=value??"",Height=36};
            fields.Children.Add(input);
            return input;
        };
        var server=field("Server address",cdn.Server);
        var port=field("Port",cdn.Port==0?"":cdn.Port.ToString());
        var host=field("TLS SNI (certificate hostname)",cdn.Host);
        var wsHost=field("WebSocket Host (defaults to SNI)",cdn.Https?"":cdn.EffectiveWsHost());
        var path=field("WebSocket path",cdn.Path??"");
        fields.Children.Add(new TextBlock{Text="VLESS UUID",Margin=new Thickness(0,12,0,4)});
        var uuid=new PasswordBox{Password=cdn.Id??"",Background=domain.Background,Foreground=w.Foreground,
            Padding=new Thickness(8),BorderBrush=domain.BorderBrush};
        fields.Children.Add(uuid);
        var user=field("Proxy username (optional)",cdn.Username);
        fields.Children.Add(new TextBlock{Text="Proxy password",Margin=new Thickness(0,12,0,4)});
        var password=new PasswordBox{Password=cdn.Password??"",Background=domain.Background,
            Foreground=w.Foreground,Padding=new Thickness(8),BorderBrush=domain.BorderBrush};
        fields.Children.Add(password);
        var message=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,12),
            Text="Saved for this Windows account. Applies to PC and phones."};
        body.Children.Add(message);
        var actions=new System.Windows.Controls.Primitives.UniformGrid{Columns=2};
        var test=new Button{Content="Test TLS",Margin=new Thickness(0,0,5,0)};
        var save=new Button{Content="Save mode",Margin=new Thickness(5,0,0,0)};
        actions.Children.Add(test);actions.Children.Add(save);body.Children.Add(actions);
        var importButton=new Button{Content="Paste VLESS or Trojan link",Margin=new Thickness(0,12,0,0)};
        body.Children.Insert(1,importButton);
        var entries=(cdn.Saved??(String.IsNullOrEmpty(cdn.Server)?new CdnProfile[0]:new[]{cdn.CopyEntry()})).ToList();
        var bar=new DockPanel{Margin=new Thickness(0,12,0,0)};
        var add=new Button{Content="+ New",Margin=new Thickness(6,0,0,0)};
        var remove=new Button{Content="Delete",Background=System.Windows.Media.Brushes.Maroon,Foreground=System.Windows.Media.Brushes.White,Margin=new Thickness(6,0,0,0)};
        var picker=new ComboBox{Style=(Style)w.Resources["PhonePicker"],Height=36};
        DockPanel.SetDock(remove,Dock.Right);
        DockPanel.SetDock(add,Dock.Right);
        bar.Children.Add(remove);bar.Children.Add(add);bar.Children.Add(picker);
        body.Children.Insert(1,bar);
        var nameBox=new TextBox{Height=36,MaxLength=80};
        var nameLabel=new TextBlock{Text="Profile name (optional)",Margin=new Thickness(0,12,0,4)};
        body.Children.Insert(3,nameLabel);body.Children.Insert(4,nameBox);
        Action refresh=()=>{
            bool proxy=https.IsChecked==true;
            bool active=local.IsChecked!=true;
            test.Content=proxy?"Test CONNECT":"Test TLS";
            fields.Visibility=nameBox.Visibility=nameLabel.Visibility=active?Visibility.Visible:Visibility.Collapsed;
            test.IsEnabled=active;
            ((TextBlock)fields.Children[4]).Text=proxy?"TLS hostname (defaults to server name)":"TLS SNI (certificate hostname)";
            ((TextBlock)fields.Children[10]).Text=trojan.IsChecked==true?"Trojan password":"VLESS UUID";
            for(int i=6;i<fields.Children.Count;i++)
                fields.Children[i].Visibility=(i>=12)==proxy?Visibility.Visible:Visibility.Collapsed;
            message.Text=!active?"Local uses your original SNI settings. Saved servers stay available.":
                proxy?"TCP only. Other UDP is blocked.":"WebSocket + TLS. Use the certificate hostname supplied by your provider.";
        };
        bool filling=false;
        Action changed=()=>{
            if(!filling && local.IsChecked!=true){
                if(picker.SelectedIndex>=0 && entries[picker.SelectedIndex].Kind!=null)picker.SelectedIndex=-1;
                uuid.Clear();password.Clear();user.Clear();
            }
            refresh();
        };
        https.Checked+=delegate{changed();};
        remote.Checked+=delegate{changed();};
        trojan.Checked+=delegate{changed();};
        local.Checked+=delegate{picker.SelectedIndex=-1;refresh();};
        Action<CdnProfile> populate=p=>{
            filling=true;
            if(p.Https)https.IsChecked=true;
            else if(p.Trojan)trojan.IsChecked=true;
            else remote.IsChecked=true;
            nameBox.Text=p.Name??"";
            server.Text=p.Server??"";
            port.Text=p.Port==0?"":p.Port.ToString();
            host.Text=p.Host??"";
            wsHost.Text=p.EffectiveWsHost()??"";
            path.Text=p.Path??"";
            uuid.Password=p.Id??"";
            user.Text=p.Username??"";
            password.Password=p.Password??"";
            filling=false;
            refresh();
        };
        picker.ItemsSource=entries;
        picker.SelectionChanged+=delegate{
            remove.IsEnabled=picker.SelectedIndex>=0;
            if(remove.IsEnabled){
                var chosen=(CdnProfile)picker.SelectedItem;
                if(chosen.Kind!=null){
                    local.IsChecked=remote.IsChecked=https.IsChecked=trojan.IsChecked=false;
                    server.Clear();host.Clear();wsHost.Clear();password.Clear();uuid.Clear();user.Clear();
                    fields.Visibility=Visibility.Collapsed;
                    nameBox.Visibility=nameLabel.Visibility=Visibility.Collapsed;
                    test.IsEnabled=false;
                    message.Text="Select Save mode to use this profile, or Edit on the VPN page to change it.";
                }else{populate(chosen);refresh();}
            }
        };
        picker.SelectedIndex=cdn.Selected>=0 && cdn.Selected<entries.Count?cdn.Selected:-1;
        remove.IsEnabled=picker.SelectedIndex>=0;
        if(!UsingCdn || cdn.Kind!=null)local.IsChecked=true;
        refresh();
        add.Click+=delegate{picker.SelectedIndex=-1;populate(new CdnProfile());server.Focus();};
        remove.Click+=delegate{
            int index=picker.SelectedIndex;
            if(index<0)return;
            entries.RemoveAt(index);
            picker.Items.Refresh();
            picker.SelectedIndex=-1;
            populate(new CdnProfile());
            local.IsChecked=true;
            message.Text="Profile removed. Save mode to confirm or close to cancel.";
        };
        importButton.Click+=delegate{
            try{
                var link=Clipboard.GetText();
                var p=ParseLink(link);
                if(p.Kind==PlainWs){
                    entries.Add(p);
                    picker.Items.Refresh();
                    picker.SelectedIndex=entries.Count-1;
                    message.Text="No TLS. This proxy connection is unencrypted. Save mode to confirm.";
                    return;
                }
                picker.SelectedIndex=-1;
                populate(p);
                message.Text="Imported as a new profile. Review before saving."+
                    (link.IndexOf("fp=",StringComparison.OrdinalIgnoreCase)>=0?" Browser fingerprint ignored.":"");
            }catch(System.Runtime.InteropServices.COMException){message.Text="Clipboard busy. Try again.";}
            catch(Exception e){message.Text=e.Message;}
        };
        Func<CdnProfile> read=()=>{
            int number;int.TryParse(port.Text,out number);
            var p=new CdnProfile{Name=nameBox.Text.Trim(),Trojan=trojan.IsChecked==true,Server=server.Text.Trim().ToLowerInvariant(),Port=number,
                WsHost=https.IsChecked==true?null:wsHost.Text.Trim().ToLowerInvariant(),
                Host=host.Text.Trim().ToLowerInvariant(),Path=path.Text.Trim(),Id=https.IsChecked==true?null:uuid.Password.Trim(),Enabled=true,
                Https=https.IsChecked==true,Username=https.IsChecked==true?user.Text.Trim():null,
                Password=https.IsChecked==true?password.Password:null};
            if(p.Https && p.Host=="")p.Host=p.Server;
            p.Validate();return p;
        };
        test.Click+=async delegate{
            try{
                var p=read();
                bar.IsEnabled=importButton.IsEnabled=fields.IsEnabled=modes.IsEnabled=test.IsEnabled=save.IsEnabled=false;
                message.Text="Checking TLS certificate...";
                using(var client=new TcpClient(AddressFamily.InterNetwork)){
                    var probe=Task.Run(()=>{
                        client.Connect(p.Server,p.Port);
                        SslPolicyErrors validation=SslPolicyErrors.None;
                        using(var tls=new SslStream(client.GetStream(),false,(sender,cert,chain,errors)=>{
                            validation=errors;
                            return errors==SslPolicyErrors.None;
                        })){
                            try{
                                tls.AuthenticateAsClient(p.Host,null,System.Security.Authentication.SslProtocols.None,false);
                            }catch(System.Security.Authentication.AuthenticationException){
                                if((validation & SslPolicyErrors.RemoteCertificateNameMismatch)!=0)
                                    throw new IOException("Certificate mismatch for "+p.Host+". Use the TLS SNI from your provider's link.");
                                if(validation!=SslPolicyErrors.None)
                                    throw new IOException("Certificate validation failed. "+validation);
                                throw;
                            }
                            if(p.Https) TestConnect(tls,p);
                        }
                    });
                    if(await Task.WhenAny(probe,Task.Delay(8500))!=probe) throw new Exception("TLS test timed out.");
                    await probe;
                }
                message.Text=p.Https?"TLS verified and CONNECT to example.com accepted.":"TLS certificate verified. WebSocket path and UUID still need a live connection.";
            }catch(Exception e){message.Text=e.GetBaseException().Message;}
            finally{bar.IsEnabled=importButton.IsEnabled=modes.IsEnabled=save.IsEnabled=fields.IsEnabled=test.IsEnabled=true;}
        };
        save.Click+=delegate{
            try{
                var saved=entries.ToList();
                int index=picker.SelectedIndex;
                CdnProfile next;
                if(index>=0 && saved[index].Kind!=null){
                    next=saved[index].CopyEntry();
                }else if(local.IsChecked==true){
                    next=new CdnProfile();
                }else{
                    next=read();
                    if(index<0){index=saved.Count;saved.Add(next.CopyEntry());}
                    else saved[index]=next.CopyEntry();
                }
                next.Saved=saved.ToArray();
                next.Selected=next.Enabled?index:-1;
                SaveProfile(next);ShowMode();dialog.Close();
            }catch(Exception e){message.Text=e.Message;}
        };
        ThemeTitle(dialog);
        if(selftest) dialog.ContentRendered+=delegate{dialog.Close();};
        dialog.ShowDialog();
    }
}









partial class PanelApp {
    public class DnsSettings {
        public bool Enabled;
        public string Protocol="DoH", Server="1.1.1.1", Tls="cloudflare-dns.com", Overrides="", Domains="", Alternate="";
    }
    static string DnsSettingsPath {get{return Path.Combine(storage,"dns-settings.json");}}
    static DnsSettings ReadDnsSettings(){
        return File.Exists(DnsSettingsPath)?serializer.Deserialize<DnsSettings>(File.ReadAllText(DnsSettingsPath)):new DnsSettings();
    }
    static string[] DnsLines(string s){
        return (s??"").Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries).Select(x=>x.Trim()).Where(x=>x.Length>0).ToArray();
    }
    static void CheckResolver(string s){
        IPAddress ip;
        if(!IPAddress.TryParse(s,out ip))throw new FormatException("Enter a resolver IP address.");
    }
    static string CheckedDnsName(string s){
        s=s.Trim().TrimEnd('.').ToLowerInvariant();
        if(Uri.CheckHostName(s)!=UriHostNameType.Dns || s.Contains("_") || s.Length>253)throw new FormatException("Invalid DNS hostname: "+s);
        return s;
    }
    static string ApplyDnsSettings(string json){
        return WithDnsSettings(json,ReadDnsSettings());
    }
    static string WithDnsSettings(string json,DnsSettings settings){
        if(!settings.Enabled)return json;
        CheckResolver(settings.Server);
        if(!new[]{"UDP","DoH","DoT"}.Contains(settings.Protocol))throw new FormatException("Choose a DNS protocol.");
        var doc=(Map)serializer.DeserializeObject(json);
        var route=(Map)doc["route"];
        var resolver=new Map{{"tag","custom-dns"},{"type",settings.Protocol=="UDP"?"udp":settings.Protocol=="DoH"?"https":"tls"},{"server",settings.Server}};
        if(settings.Protocol!="UDP")resolver["tls"]=new {enabled=true,server_name=CheckedDnsName(settings.Tls)};
        if(settings.Protocol=="DoH")resolver["path"]="/dns-query";
        var outbound=(Map)((object[])doc["outbounds"])[0];
        if((string)outbound["type"]!="direct"){
            if((string)outbound["type"]=="http" || (string)outbound["type"]=="ssh"){
                if(settings.Protocol=="UDP" || DnsLines(settings.Domains).Length>0)
                    throw new FormatException("This VPN supports TCP only. Select DoH or DoT and clear alternate UDP DNS.");
            }
            resolver["detour"]=outbound["tag"];
        }
        var servers=new System.Collections.Generic.List<object>{resolver,new {type="local",tag="bootstrap"}};
        var dnsRules=new System.Collections.Generic.List<object>();
        var hosts=new Map();
        foreach(var line in DnsLines(settings.Overrides)){
            var pair=line.Split('=');
            if(pair.Length!=2)throw new FormatException("Use hostname = IP for each override.");
            var name=CheckedDnsName(pair[0]);
            var ip=pair[1].Trim();
            CheckResolver(ip);
            if(hosts.ContainsKey(name))throw new FormatException("Duplicate hostname: "+name);
            hosts.Add(name,new[]{ip});
        }
        if(hosts.Count>0){
            servers.Add(new Map{{"type","hosts"},{"tag","custom-hosts"},{"predefined",hosts}});
            dnsRules.Add(new {domain=hosts.Keys.ToArray(),action="route",server="custom-hosts"});
        }
        var domains=DnsLines(settings.Domains).Select(CheckedDnsName).Distinct().ToArray();
        if(domains.Length>0){
            CheckResolver(settings.Alternate);
            var alternate=new Map{{"type","udp"},{"tag","alternate-dns"},{"server",settings.Alternate}};
            if((string)outbound["type"]!="direct")alternate["detour"]=outbound["tag"];
            servers.Add(alternate);
            dnsRules.Add(new {domain_suffix=domains,action="route",server="alternate-dns"});
        }
        doc["dns"]=new {servers=servers.ToArray(),rules=dnsRules.ToArray(),final="custom-dns"};
        route["default_domain_resolver"]="custom-dns";
        var rules=((object[])route["rules"]).Cast<Map>().Where(r=>!r.ContainsKey("action") || (string)r["action"]!="hijack-dns");
        route["rules"]=new object[]{new {port=53,action="hijack-dns"}}.Concat(rules.Cast<object>()).ToArray();
        return serializer.Serialize(doc);
    }
    void SetupDnsSettings(){
        var status=Find<TextBlock>("DnsStatus");
        DnsSettings settings=new DnsSettings();
        try{settings=ReadDnsSettings();}catch{status.Text="Could not read saved DNS settings.";}
        Find<CheckBox>("CustomDns").IsChecked=settings.Enabled;
        Find<ComboBox>("DnsProtocol").SelectedIndex=Array.IndexOf(new[]{"UDP","DoH","DoT"},settings.Protocol);
        Find<TextBox>("DnsServer").Text=settings.Server;
        Find<TextBox>("DnsTls").Text=settings.Tls;
        Find<TextBox>("DnsOverrides").Text=settings.Overrides;
        Find<TextBox>("DnsDomains").Text=settings.Domains;
        Find<TextBox>("DnsAlternate").Text=settings.Alternate;
        Find<Button>("SaveDns").Click+=delegate{
            if(!CanSwitch())return;
            try{
                var choice=Find<ComboBox>("DnsProtocol").SelectedItem as ComboBoxItem;
                var next=new DnsSettings{Enabled=Find<CheckBox>("CustomDns").IsChecked==true,
                    Protocol=choice==null?"":choice.Content.ToString(),Server=Find<TextBox>("DnsServer").Text.Trim(),
                    Tls=Find<TextBox>("DnsTls").Text.Trim(),Overrides=Find<TextBox>("DnsOverrides").Text,
                    Domains=Find<TextBox>("DnsDomains").Text,Alternate=Find<TextBox>("DnsAlternate").Text.Trim()};
                using(var reader=new StreamReader(Resource("profile")))WithDnsSettings(ApplyCdn(reader.ReadToEnd(),cdn),next);
                Directory.CreateDirectory(storage);
                var temp=DnsSettingsPath+".tmp";
                File.WriteAllText(temp,serializer.Serialize(next));
                if(File.Exists(DnsSettingsPath))File.Replace(temp,DnsSettingsPath,null);else File.Move(temp,DnsSettingsPath);
                status.Text="Saved. Applies when PC or phone tunnels start.";
            }catch(Exception e){status.Text=e.Message;}
        };
        Find<Button>("DnsHostEdit").Click+=delegate{Navigate("Vpn");EditMode();};
        Find<Button>("DnsTest").Click+=async delegate{
            var b=Find<Button>("DnsTest");var result=Find<TextBlock>("DnsTestResult");
            b.IsEnabled=false;result.Text="Testing...";
            var clock=Stopwatch.StartNew();
            try{result.Text=await ResolveName(Find<TextBox>("DnsTestName").Text.Trim())+"  /  "+clock.ElapsedMilliseconds+" ms";}
            catch(Exception e){result.Text=e.Message;}
            finally{b.IsEnabled=true;}
        };
    }
}
