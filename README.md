# JumpShip

New PC? Let your apps jump ship. JumpShip takes stock of the old PC, pairs with the new one over your Wi-Fi with a code, and brings over the apps, settings, logins and caches you tick. The rest stays ashore.

![JumpShip](assets/jumpship.png)

> **1.0.0 is the first release and has not been tried on a wide range of PCs yet.** Keep the old PC as it is until you are happy with the new one. JumpShip never changes or deletes your files on the old PC.

## How to use it

1. Install `JumpShip-Setup.exe` from [Releases](https://github.com/Succuby/jumpship/releases) on **both** PCs. It is unsigned, so SmartScreen may warn: **More info → Run anyway**.
2. Old PC: choose **This is the old PC**. After the scan it shows a pairing code. Keep the window open.
3. New PC: choose **This is the new PC**, pick the old one and type the code.
4. Tick what you want and press **Bring aboard**.

## What comes over

| Tab | What it holds | Ticked at the start |
|---|---|---|
| **Apps** | Everything Windows Package Manager (winget) can install. The new PC downloads a fresh, current version from the official source | yes, if it fits and is not already there |
| **Settings** | App settings folders, browser bookmarks, Git settings, game saves | only with an app that is being installed |
| **Logins** | Firefox and Thunderbird profiles, SSH keys, AWS / Kubernetes / npm logins, saved Wi-Fi networks (if you allow it on the old PC) | never |
| **Caches** | App caches over 5 MB, npm and pip downloads | never |
| **By hand** | Programs winget does not have, with a link to each. Steam games open in Steam | |

## What stays behind

- **Hardware software that does not fit.** The new PC's graphics card, processor, maker and plugged-in devices are checked. NVIDIA software is blocked on an AMD PC and the other way round, together with its settings. Drivers for other hardware are never installed. Software for Razer, Logitech, Corsair and similar starts unticked if no such device is plugged in, and so do tools made for another PC brand.
- **Graphics shader caches**, because they are built for one graphics card.
- **Passwords and sign-ins in Chrome, Edge, Brave, Vivaldi and Opera, and in most desktop apps.** Windows locks them to the old PC, and JumpShip does not try to break that. Turn on browser sync, or sign in again.
- **Licence activations.** Paid apps may ask for your key again.

## Safety

- The two PCs talk directly over the local network. Nothing is uploaded. Only the app downloads use the internet.
- The connection is encrypted (fresh ECDH P-256 keys mixed with the pairing code, AES-256, HMAC-SHA256). Nothing is shown to a PC that does not know the code. After five wrong codes the old PC makes a new one.
- The old PC can switch off logins completely.
- Files that would be replaced on the new PC are copied to `%LOCALAPPDATA%\JumpShip\Backup` first.
- Setup adds firewall rules for JumpShip that allow the local network only (TCP 47811, UDP 47810). Uninstall removes them.
- Installing an app accepts its licence terms for you, and JumpShip says so before it starts.

## If the PCs do not find each other

Both must be on the same network. Guest Wi-Fi often keeps devices apart. You can type the address shown on the old PC instead of picking its name.

## Build

Needs only Windows (the C# compiler of .NET Framework 4.x ships with it):

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1
```

`python tools/make_icon.py` (Pillow) redraws the logo.

## License

MIT. Part of [Booty Bay](https://bootybay.quest).
