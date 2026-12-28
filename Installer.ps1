$ErrorActionPreference='Stop'
$v=(Get-Content VERSION -Raw).Trim()
if($v -notmatch '^\d+\.\d+\.\d+$'){throw 'Invalid version'}
$cache=New-Item -ItemType Directory -Force .build
$zip=Join-Path $cache.FullName 'wix.zip'
if(!(Test-Path $zip)){
    Invoke-WebRequest -UseBasicParsing 'https://api.nuget.org/v3-flatcontainer/wixsharp.wix.bin/3.14.1/wixsharp.wix.bin.3.14.1.nupkg' -OutFile $zip
}
if((Get-FileHash $zip).Hash -ne 'E1864FCA96756322EAA1D8AC64BB9EC2CA83ADCD25B2DA08126CAB8AD9C681F2'){throw 'WiX checksum mismatch'}
Expand-Archive -LiteralPath $zip -DestinationPath .build/wix -Force
$bin='.build\wix\tools\bin'
& "$bin\candle.exe" -nologo -arch x64 "-dRelease=$v" -out .build\Setup.wixobj Setup.wxs
if($LASTEXITCODE){throw 'Installer compilation failed'}
& "$bin\light.exe" -nologo -sval -spdb -out "Nivaro-$v-Setup.msi" .build\Setup.wixobj
if($LASTEXITCODE){throw 'Installer linking failed'}
$compiler="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
"[assembly: System.Reflection.AssemblyVersion(`"$v.0`")]" | Set-Content .build\SetupVersion.cs -Encoding ASCII
& $compiler /nologo /target:winexe /platform:x64 /win32icon:Source\Nivaro.ico "/resource:Nivaro-$v-Setup.msi,package" "/out:Nivaro-$v-Setup.exe" Setup.cs .build\SetupVersion.cs
if($LASTEXITCODE){throw 'Setup EXE compilation failed'}


