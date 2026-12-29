"""Run from the repo root on Windows with local WiX tools, engine and .NET Framework."""
from pathlib import Path
import tempfile, shutil, subprocess as sp, json, zipfile, time, hashlib, threading, uuid
from http.server import BaseHTTPRequestHandler,ThreadingHTTPServer

base=Path.cwd()
top=Path(tempfile.mkdtemp(prefix="UpdateTest ",dir=base/".build"))
print(top,flush=True)
target=top/'Custom Apps'/'My Nivaro'
profile=top/'LocalData'
wix=base/'.build/wix/tools/bin'
msi=top/'Test.msi'
shortcut=target/'Try Nivaro.lnk'
files=['Nivaro.exe','libcronet.dll','sing-box.exe','LICENSE','SNI.json','Start.cmd','Readme.txt']
def ps(script,where):
    sp.run(['pwsh.exe','-NoProfile','-Command',"$ErrorActionPreference='Stop';"+script],cwd=where,check=True)
def digest(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()
def wait(fn):
    for _ in range(240):
        if fn():return
        time.sleep(.2)
    raise RuntimeError('timeout '+str(top))
class Feed(BaseHTTPRequestHandler):
    def do_GET(self):
        if self.path=='/web/latest':
            self.send_response(302);self.send_header("Location",f"http://127.0.0.1:{feed.server_port}/web/tag/v0.8.47");self.end_headers();return
        elif self.path=='/web/expanded_assets/v0.8.47':
            data=f'<li><a href="/baraa123457/Nivaro/releases/download/v0.8.47/Nivaro-0.8.47.zip"></a><span>sha256:{hashlib.sha256(payload).hexdigest()}</span></li>'.encode()
        elif self.path=='/web/download/v0.8.47/Nivaro-0.8.47.zip':data=payload
        elif self.path=='/latest' and (top/'limited').exists():self.send_error(403);return
        elif self.path=='/latest':
            data=json.dumps(dict(tag_name='v0.8.47',assets=[dict(id=123,name='Nivaro-0.8.47.zip',size=len(payload),digest='sha256:'+hashlib.sha256(payload).hexdigest())])).encode()
        elif self.path=='/assets/123':data=payload
        else:self.send_error(404);return
        self.send_response(200);self.send_header('Content-Length',str(len(data)));self.end_headers();self.wfile.write(data)
feed=ThreadingHTTPServer(('127.0.0.1',0),Feed)
threading.Thread(target=feed.serve_forever,daemon=True).start()
def build(version):
    d=top/version
    shutil.copytree('Source',d/'Source')
    for f in ['Rebuild.ps1','Setup.wxs']+files[1:]:
        if f in ('sing-box.exe','libcronet.dll'): (d/f).write_bytes(b'test placeholder')
        else: shutil.copy2(f,d)
    p=d/'Source/Panel.cs'
    s=p.read_text(encoding='utf-8-sig').replace('0.8.47',version).replace('Version(0,8,47)','Version('+version.replace('.',',')+')')
    s=s.replace('https://api.github.com/repos/baraa123457/Nivaro/releases/',f'http://127.0.0.1:{feed.server_port}/')
    s=s.replace('https://github.com/baraa123457/Nivaro/releases/',f'http://127.0.0.1:{feed.server_port}/web/')
    # Only the disposable fixtures bypass elevation, prompts and real user data.
    s=s.replace('Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)','@"'+str(profile)+'"')
    s=s.replace('if(!test&&!new WindowsPrincipal','if(false&&!test&&!new WindowsPrincipal')
    s=s.replace('MessageBox.Show(w,"Cannot update "', 'File.AppendAllText(Path.Combine(root,"failure.txt"),"Cannot update "').replace('ex.Message,"Nivaro update");','ex.Message);')
    s=s.replace('}else GithubUpdate(background:true);','''}
         File.AppendAllText(Path.Combine(root,"opened.txt"),Release+" "+domain.Text+" "+Directory.GetCurrentDirectory()+Environment.NewLine);
         if(File.Exists(Path.Combine(root,"go"))){
             File.Delete(Path.Combine(root,"go"));
             Find<Button>("Update").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
         }else w.Dispatcher.InvokeAsync(()=>w.Close());''')
    s=s.replace('updateStatus.Text=message;', 'File.AppendAllText(Path.Combine(root,"flow.txt"),message+"\\n");updateStatus.Text=message;')
    p.write_text(s,encoding='utf8')
    p=d/'Source/Updater.cs'
    s=p.read_text(encoding='utf-8-sig').replace('Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)','@"'+str(profile)+'"')
    s=s.replace('MessageBox.Show(message,"Nivaro update");','Record("Rollback dialog suppressed by test");').replace('MessageBox.Show(e.Message,"Nivaro update");','Record("Helper failure");')
    p.write_text(s,encoding='utf8')
    (d/'Readme.txt').write_text(version)
    (d/'SNI.json').write_text((d/'SNI.json').read_text(encoding='utf-8-sig')+' '*int(version.split('.')[-1]))
    ps('& .\\Rebuild.ps1;exit $LASTEXITCODE',d)
    return d
old=build('0.8.39')
new=build('0.8.47')
z=top/'feed.zip'
with zipfile.ZipFile(z,'w',zipfile.ZIP_DEFLATED) as out:
    for f in files:out.write(new/f,'Nivaro-0.8.47/'+f)
    out.writestr('Nivaro-0.8.47/LastSNI.txt','must-not-overwrite.example')
payload=z.read_bytes()
s=(old/'Setup.wxs').read_text(encoding='utf-8-sig')
for guid in ['A94559AC-630A-40D3-8547-50B6D73D69BE','0F338102-0437-4FCD-B84E-4C60DBFD154C']:
    s=s.replace(guid,str(uuid.uuid4()).upper())
s=s.replace('Name="Nivaro" Manufacturer','Name="Nivaro isolated test" Manufacturer').replace('Software\\Nivaro','Software\\NivaroTest'+uuid.uuid4().hex)
s=s[:s.index('<Shortcut Id="Desktop"')]+'''<Shortcut Id="TestShortcut" Directory="INSTALLDIR" Name="Try Nivaro" Target="[#Exe]" WorkingDirectory="LocalAppDataFolder"/>
              '''+s[s.index('<RemoveFolder'):]
(old/'Setup.wxs').write_text(s,encoding='utf8')
sp.run([wix/'candle.exe','-nologo','-arch','x64','-dRelease=0.8.39','Setup.wxs'],cwd=old,check=True)
sp.run([wix/'light.exe','-nologo','-sval','-spdb','-out',msi,'Setup.wixobj'],cwd=old,check=True)
sp.run(f'msiexec.exe /i "{msi}" /qn /norestart INSTALLDIR="{target}" /l*v "{top}/install.log"',check=True)
try:
    assert shortcut.exists()
    linkhash=digest(shortcut)
    log=profile/'Nivaro/update.log'
    opened=target/'opened.txt'
    (target/'LastSNI.txt').write_text('kept.example')
    (target/'custom.ini').write_text('keep')
    (profile/'Nivaro').mkdir(parents=True,exist_ok=True)
    (profile/'Nivaro/local-ws.txt').write_text('custom.example')
    def start():
        ps("Start-Process -FilePath '"+str(shortcut)+"' -WindowStyle Hidden",top)
    with (target/'Readme.txt').open('rb') as locked:
        (target/'go').touch()
        start()
        wait(lambda:log.exists() and 'Previous version retained' in log.read_text())
        wait(lambda:opened.exists() and len(opened.read_text().splitlines())>=2)
    assert all(digest(target/f)==digest(old/f) for f in files)
    print('PASS locked file, complete rollback and reopen',flush=True)
    wait(lambda:not list(target.glob('.nivaro-*')))
    (top/'limited').touch()
    (target/'go').touch()
    start()
    wait(lambda:'Restart verified' in log.read_text())
    wait(lambda:not list(target.glob('.nivaro-*')))
    assert all(digest(target/f)==digest(new/f) for f in files)
    assert list(target.parent.rglob('Nivaro.exe'))==[target/'Nivaro.exe']
    assert (target/'LastSNI.txt').read_text()=='kept.example' and (target/'custom.ini').read_text()=='keep'
    assert (profile/'Nivaro/local-ws.txt').read_text()=='custom.example'
    assert digest(shortcut)==linkhash
    start()
    wait(lambda:opened.read_text().count('0.8.47 kept.example')>=2)
    print(opened.read_text())
    print('PASS same path, unchanged shortcut, new version, preserved settings, single copy')
finally:
    feed.shutdown()
    time.sleep(1)
    sp.run(['msiexec.exe','/x',msi,'/qn','/norestart'],check=True)



