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
$machine=(Get-Content Setup.wxs -Raw).Replace('InstallScope="perUser" InstallPrivileges="limited"','InstallScope="perMachine" InstallPrivileges="elevated"').Replace('Root="HKCU"','Root="HKLM"').Replace('A94559AC-630A-40D3-8547-50B6D73D69BE','BC376255-1290-442E-824C-95CE9299847C').Replace('0F338102-0437-4FCD-B84E-4C60DBFD154C','3EB4790F-7288-479C-A625-985243A60919')
$machine=$machine -replace '<Directory Id="LocalAppDataFolder">\s*<Directory Id="Programs" Name="Programs">','<Directory Id="ProgramFiles64Folder">' -replace '</Directory>\s*</Directory>\s*<Feature','</Directory><Feature'
$machine | Set-Content .build/Machine.wxs -Encoding UTF8
& "$bin\candle.exe" -nologo -arch x64 "-dRelease=$v" -out .build\Machine.wixobj .build\Machine.wxs
if($LASTEXITCODE){throw 'Machine MSI compilation failed'}
& "$bin\light.exe" -nologo -sval -spdb -out .build\Machine.msi .build\Machine.wixobj
if($LASTEXITCODE){throw 'Machine MSI linking failed'}
& $compiler /nologo /target:winexe /platform:x64 /win32icon:Source\Nivaro.ico "/resource:Nivaro-$v-Setup.msi,package" /resource:.build\Machine.msi,machine /out:.build\Install.exe Setup.cs .build\SetupVersion.cs
if($LASTEXITCODE){throw 'Installer helper compilation failed'}
$nsis='.build\nsis.7z'
if(!(Test-Path $nsis)){Invoke-WebRequest -UseBasicParsing 'https://github.com/electron-userland/electron-builder-binaries/releases/download/nsis-3.0.4.1/nsis-3.0.4.1.7z' -OutFile $nsis}
$hash=[Convert]::ToBase64String([Security.Cryptography.SHA512]::Create().ComputeHash([IO.File]::ReadAllBytes((Resolve-Path $nsis).Path)))
if($hash -ne 'VKMiizYdmNdJOWpRGz4trl4lD++BvYP2irAXpMilheUP0pc93iKlWAoP843Vlraj8YG19CVn0j+dCo/hURz9+Q=='){throw 'NSIS checksum mismatch'}
New-Item .build/nsis -ItemType Directory -Force | Out-Null
& tar.exe -xf $nsis -C .build/nsis
if($LASTEXITCODE){throw 'NSIS extraction failed'}
& .\.build\nsis\makensis.exe /V2 "/DVERSION=$v" Nivaro.nsi
if($LASTEXITCODE){throw 'NSIS setup compilation failed'}
