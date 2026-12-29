using System;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Media;
using System.Windows.Controls;
using System.Collections.Generic;
using Map=System.Collections.Generic.Dictionary<string,object>;
using Fields=System.Collections.Generic.Dictionary<string,string>;

partial class PanelApp {
    const string PlainWs="VLESS WS (no TLS)";
    static readonly string[] ManualTypes={"VMess","VLESS",PlainWs,"SOCKS5","Trojan","Shadowsocks","Shadowsocks2022","WireGuard","SSH","HTTPS"};
    static string[] Keys(string type){
        switch(type){
            case PlainWs:return new[]{"UUID","WebSocket Host","WebSocket path"};
            case "VMess":case "VLESS":return new[]{"UUID","TLS hostname","WebSocket Host","WebSocket path"};
            case "Trojan":return new[]{"Password","TLS hostname","WebSocket Host","WebSocket path"};
            case "SOCKS5":return new[]{"Username","Password"};
            case "SSH":return new[]{"Username","Password","Server host key"};
            case "HTTPS":return new[]{"TLS hostname","Username","Password"};
            case "WireGuard":return new[]{"Local address (CIDR)","Private key","Peer public key","Pre-shared key"};
            default:return new[]{"Cipher","Password"};
        }
    }
    static string Value(Fields f,string key){
        string v;
        return f.TryGetValue(key,out v)?v??"":"";
    }
    static CdnProfile ManualProfile(Fields f){
        string kind=Value(f,"Protocol");
        if(!ManualTypes.Contains(kind))throw new Exception("Choose a supported protocol.");
        int port;
        if(!int.TryParse(Value(f,"Port"),out port))throw new Exception("Enter a numeric port.");
        var p=new CdnProfile{Enabled=true,Name=Value(f,"Name"),Server=Value(f,"Server").ToLowerInvariant(),Port=port};
        p.Host=Value(f,"TLS hostname").ToLowerInvariant();
        if(p.Host=="")p.Host=p.Server;
        p.Username=Value(f,"Username");p.Password=Value(f,"Password");
        p.Https=kind=="HTTPS";p.Trojan=kind=="Trojan";
        p.WsHost=Value(f,"WebSocket Host").ToLowerInvariant();
        p.Path=Value(f,"WebSocket path");
        if(p.Path=="")p.Path="/";
        p.Id=p.Trojan?p.Password:Value(f,"UUID");
        if(!p.Https&&!p.Trojan&&kind!="VLESS"){
            p.Kind=kind;
            p.Options=f;
        }
        p.Validate();
        return p;
    }
    static void CheckManual(CdnProfile p){
        if(!ManualTypes.Contains(p.Kind)||p.Options==null)throw new Exception("Unsupported profile.");
        var f=p.Options;
        Guid id;
        if(p.Kind==PlainWs && (!Guid.TryParseExact(p.Id,"D",out id)||id==Guid.Empty||!Valid(p.EffectiveWsHost())||String.IsNullOrEmpty(p.Path)||!p.Path.StartsWith("/")||p.Path.Any(c=>c<=32||c>=127||c=='#')))
            throw new Exception("Check UUID, WebSocket host and path.");
        if(p.Kind=="VMess" && (!Guid.TryParse(p.Id,out id)||id==Guid.Empty||!Valid(p.Host)||!Valid(p.EffectiveWsHost())||!p.Path.StartsWith("/")))
            throw new Exception("Check UUID, TLS hostname, WebSocket host and path.");
        if(p.Kind=="SOCKS5" && (String.IsNullOrEmpty(p.Username)!=String.IsNullOrEmpty(p.Password)))
            throw new Exception("Fill both credentials or leave both empty.");
        if(p.Kind=="SSH" && (p.Username==""||p.Password==""||Value(f,"Server host key")==""))
            throw new Exception("Enter SSH credentials and the verified server public host key.");
        if(p.Kind.StartsWith("Shadowsocks") && (p.Password==""||Value(f,"Cipher")==""||Value(f,"Cipher").StartsWith("2022-")!=(p.Kind=="Shadowsocks2022")))
            throw new Exception("Check your Shadowsocks cipher and password.");
        if(p.Kind=="WireGuard" && Keys(p.Kind).Take(3).Any(k=>Value(f,k)==""))
            throw new Exception("Enter the tunnel address and both keys.");
    }
    static void ConfigureManual(Map doc,Map outbound,CdnProfile cdn){
        var f=cdn.Options;
        outbound["server"]=cdn.Server;
        outbound["server_port"]=cdn.Port;
        switch(cdn.Kind){
            case PlainWs:
                outbound["type"]="vless";
                outbound["uuid"]=cdn.Id;
                outbound.Remove("tls");
                outbound["transport"]=new {type="ws",path=cdn.Path,headers=new {Host=cdn.EffectiveWsHost()}};
                break;
            case "VMess":
                outbound["type"]="vmess";outbound["security"]="auto";
                outbound["uuid"]=cdn.Id;
                outbound["tls"]=new {enabled=true,server_name=cdn.Host,alpn=new[]{"http/1.1"}};
                outbound["transport"]=new {type="ws",path=cdn.Path,headers=new {Host=cdn.EffectiveWsHost()}};
                break;
            case "SOCKS5":
                outbound["type"]="socks";outbound["version"]="5";
                if(cdn.Username!=""){outbound["username"]=cdn.Username;outbound["password"]=cdn.Password;}
                break;
            case "SSH":
                outbound["type"]="ssh";outbound["user"]=cdn.Username;
                outbound["password"]=cdn.Password;outbound["host_key"]=new[]{Value(f,"Server host key")};
                break;
            case "WireGuard":
                var peer=new Map{{"address",cdn.Server},{"port",cdn.Port},{"public_key",Value(f,"Peer public key")},{"allowed_ips",new[]{"0.0.0.0/0"}}};
                if(Value(f,"Pre-shared key")!="")peer["pre_shared_key"]=Value(f,"Pre-shared key");
                outbound.Remove("server");outbound.Remove("server_port");
                outbound["type"]="wireguard";outbound["system"]=false;
                outbound["address"]=new[]{Value(f,"Local address (CIDR)")};
                outbound["private_key"]=Value(f,"Private key");
                outbound["peers"]=new[]{peer};
                var endpoints=doc.ContainsKey("endpoints")?(object[])doc["endpoints"]:new object[0];
                doc["endpoints"]=endpoints.Concat(new object[]{outbound}).ToArray();
                doc.Remove("outbounds");
                break;
            default:
                outbound["type"]="shadowsocks";outbound["method"]=Value(f,"Cipher");outbound["password"]=cdn.Password;
                break;
        }
    }
    void ManualEditor(string kind,int index=-1){
        if(index>=0 && UsingCdn && cdn.Selected==index && !CanSwitch())return;
        var list=Profiles();
        var values=index>=0?list[index].Options:new Fields();
        var win=new Window{Owner=w,Title="Nivaro   /   "+kind,Width=440,SizeToContent=SizeToContent.Height,
            MaxHeight=SystemParameters.WorkArea.Height-20,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=w.Background,Foreground=w.Foreground,Resources=w.Resources,Icon=w.Icon};
        var stack=new StackPanel{Margin=new Thickness(22)};
        win.Content=new ScrollViewer{Content=stack,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled};
        bool json=kind=="JSON profile";
        string title=kind+((kind=="VLESS"||kind=="Trojan"||kind=="VMess")?"   /   WebSocket + TLS":"");
        stack.Children.Add(new TextBlock{Text=title,FontSize=18,FontWeight=FontWeights.Bold});
        var readers=new Dictionary<string,Func<string>>();
        foreach(var key in json?new[]{"Nivaro JSON · one profile"}:new[]{"Name","Server","Port"}.Concat(Keys(kind)).ToArray()){
            string value=Value(values,key);
            stack.Children.Add(new TextBlock{Text=key,Margin=new Thickness(0,10,0,4),Foreground=Brushes.LightSteelBlue});
            if(new[]{"Password","UUID","Private key","Pre-shared key"}.Contains(key)){
                var secret=new PasswordBox{Password=value,Background=w.Background,Foreground=Brushes.White,Padding=new Thickness(8)};
                stack.Children.Add(secret);readers[key]=()=>secret.Password;
            }else{
                var input=new TextBox{Text=value,Height=json?190:36,AcceptsReturn=json,TextWrapping=json?TextWrapping.Wrap:TextWrapping.NoWrap};
                stack.Children.Add(input);readers[key]=()=>input.Text.Trim();
            }
        }
        var status=new TextBlock{TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,12),Foreground=Brushes.LightSteelBlue,
            Text=kind==PlainWs?"No TLS. The proxy connection is unencrypted.":json?"Use the field names from the manual form. Credentials are visible in JSON.":"Save to the server list, then select Use to activate."};
        stack.Children.Add(status);
        var save=new Button{Content="Save profile"};
        stack.Children.Add(save);
        save.Click+=delegate{
            try{
                var fields=json?serializer.Deserialize<Fields>(readers.First().Value()):readers.ToDictionary(x=>x.Key,x=>x.Value());
                if(!json)fields["Protocol"]=kind;
                var profile=ManualProfile(fields);
                var old=cdn;
                try{cdn=profile;Check(profile.Host);}
                finally{cdn=old;}
                var updated=list.ToList();
                if(index<0)updated.Add(profile.CopyEntry());else updated[index]=profile.CopyEntry();
                var next=index>=0&&UsingCdn&&cdn.Selected==index?profile:serializer.Deserialize<CdnProfile>(serializer.Serialize(cdn));
                next.Saved=updated.ToArray();next.Selected=UsingCdn?cdn.Selected:-1;
                SaveProfile(next);ShowMode();RefreshServers();win.Close();
            }catch(Exception e){status.Text=json?"Invalid profile. Check the JSON fields and protocol.":e.Message;}
        };
        ThemeTitle(win);
        if(selftest)win.ContentRendered+=delegate{
            if(kind=="SOCKS5"){
                var inputs=stack.Children.OfType<TextBox>().ToArray();
                inputs[0].Text="Save test";inputs[1].Text="proxy.example.org";inputs[2].Text="1080";
                save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
            if(win.IsVisible)win.Close();
        };
        win.ShowDialog();
    }
    void SetupManual(){
        var button=Find<Button>("Manual");
        var menu=new ContextMenu{Template=(ControlTemplate)w.Resources["ProtocolMenu"],HasDropShadow=false,HorizontalOffset=-130,VerticalOffset=5,PlacementTarget=button,Placement=System.Windows.Controls.Primitives.PlacementMode.Bottom,Background=w.Background,Foreground=Brushes.White};
        foreach(string name in ManualTypes.Concat(new[]{"JSON profile"})){
            string kind=name;
            var option=new MenuItem{Header=kind,Template=(ControlTemplate)w.Resources["ProtocolChoice"],HorizontalContentAlignment=HorizontalAlignment.Stretch};
            option.Click+=delegate{ManualEditor(kind);};
            menu.Items.Add(option);
        }
        button.Click+=delegate{menu.IsOpen=true;};
    }
}
