import subprocess as sp, uuid,tempfile,time,shutil,os
from pathlib import Path
base=Path.cwd()
top=Path(tempfile.mkdtemp(dir=base/'.build'))
print(top)
wix=base/'.build/wix/tools/bin'
compiler=Path(os.environ['windir'])/'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
name='TestNv'+uuid.uuid4().hex[:8]
s=Path('Setup.wxs').read_text()
for g in ['A94559AC-630A-40D3-8547-50B6D73D69BE','0F338102-0437-4FCD-B84E-4C60DBFD154C']:
 s=s.replace(g,str(uuid.uuid4()).upper())
s=s[:s.index('<Shortcut')]+s[s.index('<RemoveFolder'):]
s=s.replace('Nivaro',name)
setup=Path('Setup.cs').read_text(encoding='utf-8-sig').replace('Nivaro',name)
setup=setup[:setup.index('                if(running!=null && MessageBox')]+setup[setup.index('                folder.Text=path;working'):]
setup=setup.replace('AcceptButton=next;', 'AcceptButton=next;Shown+=delegate{if(next.Text!="Update")Environment.Exit(4);next.PerformClick();};').replace('catch(Exception ex){hint.Text=ex.Message;}','catch(Exception ex){File.WriteAllText("failure.txt",ex.ToString());Environment.Exit(3);}')
os.chdir(top)
Path('Source').mkdir()
shutil.copy(base/'Source/Nivaro.ico','Source/'+name+'.ico')
for f in ['sing-box.exe','libcronet.dll','SNI.json','Start.cmd','Readme.txt','LICENSE']:Path(f).write_text('test')
Path('Setup.wxs').write_text(s)
for v in ['0.8.40','0.8.41']:
 Path('version.cs').write_text('[assembly:System.Reflection.AssemblyVersion("'+v+'.0")]')
 Path('form.cs').write_text('using System.Windows.Forms;class App{static void Main(){var f=new Form{Text="Test"};f.Shown+=delegate{System.IO.File.AppendAllText(Application.StartupPath+@"\\opened.txt","'+v+' ");'+('f.Close();' if v.endswith('41') else '')+'};Application.Run(f);}}')
 sp.check_call([compiler,'/nologo','/target:winexe','/out:'+name+'.exe','form.cs','version.cs'])
 sp.check_call([wix/'candle.exe','-nologo','-arch','x64','-dRelease='+v,'Setup.wxs'])
 sp.check_call([wix/'light.exe','-nologo','-sval','-spdb','-out',v+'.msi','Setup.wixobj'])
Path('Setup.cs').write_text(setup,encoding='utf-8-sig')
sp.check_call([compiler,'/nologo','/target:winexe','/resource:0.8.41.msi,package','Setup.cs','version.cs'])
d=top/'Custom Folder'
sp.check_call(f'msiexec /i "{top}\\0.8.40.msi" /qn INSTALLDIR="{d}"')
old=sp.Popen([d/(name+'.exe')])
try:
 time.sleep(2)
 (d/'LastSNI.txt').write_text('kept')
 sp.check_call(['.\\Setup.exe'],timeout=60)
 time.sleep(2)
 assert old.poll()==0 and (d/'opened.txt').read_text()=='0.8.40 0.8.41 ' and (d/'LastSNI.txt').read_text()=='kept'
 print('PASS setup detected active folder, closed old app, upgraded MSI in place, relaunched new version, kept settings')
finally:
 if old.poll()==None:old.terminate()
 for v in ['0.8.41','0.8.40']:sp.run(['msiexec','/x',top/(v+'.msi'),'/qn'])

