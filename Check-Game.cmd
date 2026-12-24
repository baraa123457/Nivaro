@echo off
setlocal
title Nivaro - Epic connectivity
set "cdn=modules-cdn.eac-prod.on.epicgames.com"
powershell.exe -NoProfile -Command "$ErrorActionPreference='Stop'; if((Find-NetRoute -RemoteIPAddress 1.1.1.1 | Select-Object -First 1).InterfaceAlias -ne 'PCProxy'){throw 'Start Nivaro first.'}; $servers=(Get-DnsClientServerAddress -InterfaceAlias PCProxy -AddressFamily IPv4).ServerAddresses; Write-Host ('Tunnel DNS = '+($servers -join ', ')); if($servers -notcontains '1.1.1.1'){Write-Warning 'Nivaro DNS is not active.'}; $a=Resolve-DnsName $env:cdn -DnsOnly -Type A -QuickTimeout | Where-Object IPAddress; if(!$a){throw 'No IPv4 answer'}; Write-Host 'Windows DNS lookup passed.'"
if errorlevel 1 goto failed
curl.exe -4 -fsS --max-time 12 --retry 1 -o NUL -w "Epic CDN HTTP %%{http_code}\n" https://%cdn%/
if errorlevel 1 goto failed
echo CDN homepage reachable. This does not verify the game module or login.
goto done
:failed
echo Check failed. Close the game and test again before matchmaking.
:done
if /i not "%~1"=="check" pause





