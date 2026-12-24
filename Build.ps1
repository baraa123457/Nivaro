$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
  $cache=New-Item -ItemType Directory -Force .build
  $zip=Join-Path $cache.FullName 'sing-box.zip'
  Invoke-WebRequest -UseBasicParsing 'https://github.com/SagerNet/sing-box/releases/download/v1.14.11/sing-box-1.14.11-windows-amd64.zip' -OutFile $zip
  if((Get-FileHash $zip).Hash -ne '8cccfc8e6c8f1fe5c52095f62140b86c0b507a94b94010db4281b7dec7c27405'){throw 'Engine checksum mismatch'}
  Expand-Archive -LiteralPath $zip -DestinationPath $cache.FullName -Force
  foreach($file in 'sing-box.exe','libcronet.dll','LICENSE'){Copy-Item (Join-Path $cache.FullName "sing-box-1.14.11-windows-amd64/$file") . -Force}
  & .\Rebuild.ps1
  if($LASTEXITCODE -ne 0){throw 'Compilation failed'}
} finally { Pop-Location }

