@echo off
setlocal
cd /d "%~dp0"
title Nivaro - IPv4
if /i "%~1"=="check" goto configure
powershell.exe -NoProfile -Command "$ErrorActionPreference='Stop'; if(-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){Write-Host 'Right-click Start.cmd and choose Run as administrator.'; exit 1}; if(Get-NetRoute -AddressFamily IPv4 | Where-Object { $_.DestinationPrefix -in @('0.0.0.0/1','128.0.0.0/1') }){Write-Host 'Another tunnel is active. Disconnect NetMod or your VPN before starting.'; exit 1}"
if errorlevel 1 goto done
powershell.exe -NoProfile -Command "if(Get-NetAdapter -Name PCProxy -ErrorAction SilentlyContinue){exit 1}"
if errorlevel 1 (
echo Stop the previous PCProxy window first.
goto done
)

:configure
echo Nivaro - IPv4 only - TCP 443 SNI
echo Press Enter for speedtest.net or type a hostname.
powershell.exe -NoProfile -Command "$ErrorActionPreference='Stop'; $s=[Console]::ReadLine(); if([string]::IsNullOrWhiteSpace($s)){$s='speedtest.net'}; $s=$s.Trim().ToLowerInvariant(); if($s.Length -gt 253 -or $s -cnotmatch '\A(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}\z'){Write-Host 'Invalid hostname. Do not include https:// or a path.'; exit 1}; $c=Get-Content -Raw .\SNI.json | ConvertFrom-Json; foreach($rule in $c.route.rules){if($rule.tls_spoof){$rule.tls_spoof=$s}}; $c | ConvertTo-Json -Depth 12 | Set-Content .\Command.json -Encoding ASCII; Write-Host ('SNI = '+$s)"
if errorlevel 1 goto failed
".\sing-box.exe" check -c Command.json
if errorlevel 1 goto failed
echo Configuration valid.
if /i "%~1"=="check" exit /b 0
echo Nivaro uses Cloudflare DNS on the tunnel adapter. Game processes use ordinary connections inside the tunnel.
echo Starting PCProxy. Press Ctrl+C to stop. Run Check-Game.cmd before opening Rocket League.
".\sing-box.exe" run -c Command.json
goto done
:failed
if /i "%~1"=="check" exit /b 1
:done
pause





