# Nivaro 0.8.40

Windows x64 desktop panel for a local IPv4 tunnel and individually paired WireGuard phones. The PC tunnel and phone listeners can run independently. The SNI and ping fields use rounded borders with keyboard focus highlighting.

## Install
Download the Windows x64 Setup EXE, MSI or portable ZIP from [Releases](https://github.com/baraa123457/Nivaro/releases/latest). Close earlier versions first. The EXE lets you choose a folder and launch after installation. The MSI installs for the current Windows user with Start menu and desktop shortcuts. Uninstall through Windows Settings. Saved profiles and phone identities stay on the PC.

Open VPN > + Manual to create a profile, or import VLESS WebSocket links with or without TLS and Trojan WebSocket TLS links. Select Use and press play on VPN. Press play on Proxy to start Local mode. Stop the active tunnel before switching. Local mode requires an SNI hostname. Enter a target before testing packet loss.

## Build on Windows

Use a writable checkout. Run the following in PowerShell from the repository root.

```powershell
.\Build.ps1
```

The build script downloads the pinned upstream sing-box Windows archive, verifies its SHA-256 checksum, and builds Nivaro with the .NET Framework C# compiler. The executable is unsigned. Review the source before granting administrator access.

## Run

Launch Nivaro.exe. Stop earlier versions first. For the transition from legacy version 19, extract the new ZIP separately. The old updater accepts integer versions only. Subsequent releases use three-part version numbers.

- Start the PC tunnel or select a phone and enable its listener. Use a separate QR for every phone.
- Use live domain display only with informed permission. It defaults to on. Switch it off before enabling a listener to disable it. Domain activity stays in memory. Stability logs do not contain browsing destinations.
- This build assumes an Ethernet adapter named Ethernet on 192.168.1.0/24 with router 192.168.1.1. Use only on a trusted network. No public port forwarding is needed.
- SNI sets a decoy hostname for supported TLS traffic. This does not provide anonymity or a remote exit server.

See [the user guide](Readme.txt) for details. The [sing-box engine](https://github.com/SagerNet/sing-box/releases/tag/v1.14.11) has its own [license](sing-box-LICENSE.txt).


## PC routing

PC and phone connections use the selected mode. Local mode rejects UDP 443. HTTPS and SSH modes use TCP with proxied DNS.

## Updates

Nivaro checks public releases on startup without a token. Click the version button to check again or browse other versions. Shift-click Update to select a trusted local ZIP. Online updates check the GitHub SHA-256 digest and stage the package inside the running folder. Choose Restart & update to replace that copy in place. Active tunnels stop on restart.

For maintainers, update the source and executable version first, then change VERSION on main to publish the Windows package.


Local WebSocket is optional. Its custom Host stays on the PC. UDP follows the usual route. Google HTTPS testing measures the full request through each saved server, including startup.

Share copies one profile including its credentials. Only share with trusted recipients. Ping all tests DNS over HTTPS via Google (8.8.8.8) through each profile. Blank ping fields use 8.8.8.8.

### Nivaro Test 0.8.55
Open DNS & Host to optionally choose UDP, DNS-over-HTTPS, or DNS-over-TLS. Enter the resolver IP and, for encrypted DNS, its certificate hostname. The override list uses exact hostnames and IP addresses; split DNS selects an alternate UDP resolver by suffix. Save with all tunnels stopped. The DNS test times the Windows lookup path (including any cached results). VPN WebSocket Host and TLS hostname remain profile-specific.
