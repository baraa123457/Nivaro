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
            Navigate("Proxy");
        }catch(Exception e){MessageBox.Show(e.Message,"Nivaro");}
    }
    void Navigate(string page){
        foreach(var id in new[]{"Proxy","Vpn","Phones","Quality"}){
            var active=id==page;
            Find<StackPanel>(id+"Page").Visibility=active?Visibility.Visible:Visibility.Collapsed;
            var b=Find<Button>(id+"Nav");
            b.Background=active?Brushes.MediumAquamarine:Brushes.Transparent;
            b.Foreground=active?Brushes.MidnightBlue:Brushes.LightSteelBlue;
        }
        Find<ScrollViewer>("Pages").ScrollToTop();
        if(page=="Vpn")RefreshServers();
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
            var label=new StackPanel{Margin=new Thickness(0,0,10,0)};
            label.Children.Add(new TextBlock{Text=p.Label,FontWeight=FontWeights.SemiBold,TextTrimming=TextTrimming.CharacterEllipsis});
            label.Children.Add(new TextBlock{Text=p.Protocol+"   /   "+p.Server+"  "+p.Port,Foreground=Brushes.LightSteelBlue,TextTrimming=TextTrimming.CharacterEllipsis});
            label.Children.Add(new TextBlock{Text="",Foreground=Brushes.Aquamarine,FontSize=12});
            row.Children.Add(label);
            list.Children.Add(row);
        }
        Find<TextBlock>("ServerInfo").Text=data.Count==0?"Import a link or add a server to get started.":data.Count+" saved   /   Select Use to switch on the main page.";
    }
    void ImportServers(bool file){
        if(!CanSwitch())return;
        try{
            string input;
            if(file){
                var open=new Microsoft.Win32.OpenFileDialog{Filter="Text files|*.txt;*.conf|All files|*.*"};
                if(open.ShowDialog()!=true)return;
                if(new FileInfo(open.FileName).Length>1048576)throw new Exception("Choose a file smaller than 1 MB.");
                input=File.ReadAllText(open.FileName);
            }else input=Clipboard.GetText();
            if(input.Length>1048576)throw new Exception("Paste less than 1 MB.");
            var list=Profiles();
            int added=0,skipped=0;
            foreach(string item in input.Split(new[]{'\r','\n'},StringSplitOptions.RemoveEmptyEntries)){
                if(String.IsNullOrWhiteSpace(item))continue;
                if(list.Count>=200){skipped++;continue;}
                CdnProfile p;
                try{p=ParseLink(item.Trim());}catch(Exception){skipped++;continue;}
                if(list.Any(x=>x.Trojan==p.Trojan && x.Id==p.Id && x.Server==p.Server && x.Port==p.Port && x.Host==p.Host && x.EffectiveWsHost()==p.EffectiveWsHost() && x.Path==p.Path)){skipped++;continue;}
                list.Add(p);added++;
            }
            if(added>0){
                var next=serializer.Deserialize<CdnProfile>(serializer.Serialize(cdn));
                next.Saved=list.ToArray();
                if(!UsingCdn)next.Selected=-1;
                SaveProfile(next);
                RefreshServers();
            }
            Find<TextBlock>("ServerInfo").Text=added+" added   /   "+skipped+" skipped (duplicates, invalid or over 200)";
        }catch(Exception e){MessageBox.Show(e.Message,"Nivaro");}
    }
    async Task PingServers(){
        var b=Find<Button>("PingServers");
        var data=Profiles();
        if(data.Count==0)return;
        var rows=Find<StackPanel>("Servers").Children.Cast<DockPanel>().ToArray();
        b.IsEnabled=false;
        try{
            using(var limit=new System.Threading.SemaphoreSlim(5)){
                await Task.WhenAll(data.Select(async (p,i)=>{
                    var text=(TextBlock)rows[i].Children.OfType<StackPanel>().Last().Children[2];
                    if(p.Kind=="WireGuard"){text.Text="UDP endpoint";return;}
                    await limit.WaitAsync();
                    try{
                        text.Text="Testing...";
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
        }finally{b.IsEnabled=true;}
    }
    void SetupNavigation(){
        foreach(var page in new[]{"Proxy","Vpn","Phones","Quality"}){
            string id=page;
            Find<Button>(id+"Nav").Click+=delegate{Navigate(id);};
        }
        Find<Button>("LocalOnly").Click+=delegate{SelectMode(-1);};
        Find<Button>("ClipboardImport").Click+=delegate{ImportServers(false);};
        Find<Button>("FileImport").Click+=delegate{ImportServers(true);};
        Find<Button>("Manage").Click+=delegate{EditMode();RefreshServers();};
        Find<Button>("PingServers").Click+=async delegate{await PingServers();};
        Navigate("Proxy");
    }
}
