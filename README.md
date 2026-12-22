# JumpShip

New PC? Let your apps jump ship. JumpShip takes stock of the old PC, pairs with the new one over your Wi-Fi with a code, and brings over your apps, their data and caches, and your logins — so the new PC is ready to use without signing in everywhere again. Tick what you want; the rest stays ashore.

![JumpShip](assets/jumpship.png)

> **1.0 is young and has not been tried on a wide range of PCs yet.** Keep the old PC as it is until you are happy with the new one. JumpShip only reads the old PC; it never changes or deletes anything there.

## How to use it

1. Install `JumpShip-Setup.exe` from [Releases](https://github.com/Succuby/jumpship/releases) on **both** PCs. It is unsigned, so SmartScreen may warn: **More info → Run anyway**.
2. Old PC: choose **This is the old PC**. After the scan it shows a pairing code. Keep the window open.
3. New PC: choose **This is the new PC**, pick the old one and type the code.
4. Tick what you want and press **Bring aboard**. **Close your browsers and the apps you are moving on both PCs first**, so their files can be copied and read.

## What comes over

| Tab | What it holds | Ticked at the start |
|---|---|---|
| **Apps** | Everything Windows Package Manager (winget) can install. The new PC downloads a fresh, current version from the official source | yes, if it fits and is not already there |
| **App data** | The app's whole data folder — its settings **and** caches, a true copy | with its app |
| **Logins** | Full browser profiles (Chrome, Edge, Brave, Vivaldi, Opera, Firefox, Thunderbird): saved passwords, cookies, signed-in sessions, bookmarks, history, extensions. Plus SSH keys, AWS / Kubernetes / npm logins, and saved Wi-Fi networks (if you allow it on the old PC) | yes |
| **By hand** | Programs winget does not have, with a link to each. Steam games open in Steam | |

### How your browser logins survive the move

Windows locks each browser profile's password-and-cookie key to the old PC's account, so copying the files alone would leave you logged out. JumpShip gets around this the safe way: it unwraps that key on the old PC and **re-wraps it with the new PC's own Windows protection** on arrival. Your cookies, sessions and saved passwords then open on the new PC as if they had always been there. Firefox and Thunderbird carry their own key inside the profile, so they just work.

## What still can't follow (and why)

These are real limits, not laziness — the data is tied to the old machine in a way nothing can undo:

- **Hardware software that does not fit.** NVIDIA software is blocked on an AMD PC and the other way round, together with its data. Drivers for other hardware are never installed — Windows Update brings the right ones. Software for Razer, Logitech, Corsair and the like, and tools made for another PC brand, start unticked if the matching device is not plugged in.
- **GPU shader caches**, because they are built for the old graphics card and would glitch on a different one. (Ordinary caches do travel.)
- **The newest Chrome / Edge cookies** may use a stronger lock ("app-bound encryption"). Saved passwords still move; if a site logs you out after the move, sign in once. Browser sync also fills these back in.
- **Logins kept in the Windows vault, a TPM, or Windows Hello** (some banking and work apps, a PIN, fingerprint). Set those up again on the new PC.
- **Licence activations.** Paid apps may ask for your key again.

## Safety

- The two PCs talk directly over the local network. Nothing is uploaded. Only the app downloads use the internet.
- The connection is encrypted (fresh ECDH P-256 keys mixed with the pairing code, AES-256, HMAC-SHA256), and the browser keys travel inside that encrypted channel. Nothing is shown to a PC that does not know the code; after five wrong codes the old PC makes a new one.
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
