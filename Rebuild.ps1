$fw="$env:windir\Microsoft.NET\Framework64\v4.0.30319"
& "$fw\csc.exe" /nologo /target:winexe /platform:x64 /define:UPDATER /r:System.Xaml.dll /r:$fw\WPF\PresentationFramework.dll /r:$fw\WPF\PresentationCore.dll /r:$fw\WPF\WindowsBase.dll /out:UpdateWorker.exe Source\Updater.cs
if($LASTEXITCODE){throw 'Updater compilation failed'}
& "$fw\csc.exe" /resource:UpdateWorker.exe,worker /nologo /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /win32icon:Source\Nivaro.ico /resource:Source\Nivaro.png,logo /resource:Source\Activity.json,activity /target:winexe /platform:x64 /out:Nivaro.exe /resource:Source\Phone.json,phone /resource:Source\UI.xaml,ui /resource:SNI.json,profile /r:System.Security.dll /r:$fw\WPF\WindowsBase.dll /r:$fw\WPF\PresentationCore.dll /r:$fw\WPF\PresentationFramework.dll /r:System.Xaml.dll Source\Updater.cs Source\Manual.cs Source\Navigation.cs Source\Cdn.cs Source\Panel.cs Source\PairCode.cs



