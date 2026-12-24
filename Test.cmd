@echo off
title PCProxy website check
powershell.exe -NoProfile -Command "$r=(Find-NetRoute -RemoteIPAddress 1.1.1.1 | Select-Object -First 1).InterfaceAlias; Write-Host ('Route = '+$r); if($r -ne 'PCProxy'){Write-Host 'Start PCProxy first.';exit 1}"
if errorlevel 1 goto end
for %%s in (web.facebook.com static.xx.fbcdn.net chatgpt.com www.youtube.com) do (
echo Testing %%s
curl.exe -4 -LsS --max-redirs 5 --max-time 12 -o NUL -w "HTTP %%{http_code}   %%{size_download} bytes   %%{time_total} seconds\n" https://%%s/
)
powershell.exe -NoProfile -Command "Write-Host ('Final route = '+(Find-NetRoute -RemoteIPAddress 1.1.1.1 | Select-Object -First 1).InterfaceAlias)"
:end
pause

