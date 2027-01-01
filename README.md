<p align="center"><img src="docs/images/banner.svg" width="100%" alt="Rusty Dock: Remember and restore a physical workspace"></p>
<h1 align="center"><img src="docs/images/icon.svg" width="40" height="40" align="middle" alt=""> Rusty Dock</h1>
<p align="center">
  <a href="https://github.com/rusty-win-tools/Dock/actions/workflows/windows.yml"><img src="https://github.com/rusty-win-tools/Dock/actions/workflows/windows.yml/badge.svg?branch=main" alt="Windows CI and release"></a>
  <a href="https://github.com/rusty-win-tools/Dock/actions/workflows/security.yml"><img src="https://github.com/rusty-win-tools/Dock/actions/workflows/security.yml/badge.svg?branch=main" alt="Repository security"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue" alt="MIT license"></a>
</p>
<p align="center"><a href="#windows-downloads">Install</a> &middot; <a href="#use-it">Use it</a> &middot; <a href="#shortcuts-and-data">Shortcuts</a> &middot; <a href="#build-and-test">Build</a> &middot; <a href="https://github.com/rusty-win-tools/Dock/blob/main/docs/images/icon.ico?raw=true">Windows icon</a></p>

Compare your current Windows desk with a named snapshot. For example, save the layout of a laptop, second screen, headphones and drawing tablet before unplugging the laptop. On return, check what's present and choose which window placements or playback levels to restore.

## Windows downloads

Choose the download that matches **Settings > System > About > System type**. No GitHub account is required.

| Your PC | Installer | Portable |
| --- | --- | --- |
| Intel or AMD (x64) | [Install x64](https://github.com/rusty-win-tools/Dock/releases/latest/download/Dock-windows-x64.msi) | [x64 ZIP](https://github.com/rusty-win-tools/Dock/releases/latest/download/Dock-windows-x64.zip) |
| Windows on Arm (ARM64) | [Install ARM64](https://github.com/rusty-win-tools/Dock/releases/latest/download/Dock-windows-arm64.msi) | [ARM64 ZIP](https://github.com/rusty-win-tools/Dock/releases/latest/download/Dock-windows-arm64.zip) |

- **Installer:** Close the app before updating. Run the MSI, then open **Rusty Dock** from Start. It installs for your account only. Uninstall in **Settings > Apps** without removing your data or portable copies.
- **Portable:** Extract the **entire ZIP** into a new folder and run `Dock.exe`. Keep `rusty-dock-engine.exe`, the runtime, resources and subfolders together.

Both formats contain the WinUI 3 app, its local Rust engine, .NET and the Windows App SDK.
`Dock.exe` alone is not a portable copy. To check the download in PowerShell, run
`Get-FileHash .\Dock-windows-x64.msi -Algorithm SHA256`, replacing the filename with your MSI or ZIP.
Compare the hash with the entry in [SHA256SUMS.txt](https://github.com/rusty-win-tools/Dock/releases/latest/download/SHA256SUMS.txt) from the same release.

## Use it

1. Choose **Scan now**. **This desk** shows the display arrangement and four searchable inventories. Expand a row for its ID or application path. The display numbers belong to this scan, with the primary first; they need not match Windows Settings numbers.
2. Select **Save snapshot…**, enter a name and save. This saves the **last completed scan**, not a new reading. Reusing a name offers to replace that snapshot.
3. Scan after plugging in hardware, or turn on **Watch every 10 s** for this session. The recent-change list records appearances and disappearances between successful readings. A returning saved ID is called out. Watch uses a window timer, can miss short events or pause when Windows suspends rendering, and **never applies settings**.
4. Open **Compare** or select a saved desk under **Recognized hardware**. Counts use matching Windows IDs, not similar names. Missing hardware has manual next steps; an unreadable inventory is unknown, not disconnected. Additional hardware and extra open windows are left alone.
5. Choose **Review changes…**. Check individual moves and levels, then **Apply selected**. Unique title matches on identified displays start checked. Different-title matches, missing-display fallbacks and all playback changes start unchecked. Check increases carefully; maximizing may bring a window forward.
6. **Recovery** compares the pre-change restore point with the current scan. Review the inverse operations and select which to apply. Rollback is not automatic, does not replace the point and can be retried. **Forget point** and **Remove** delete only Dock records, after confirmation.

## What Windows permits

| Inventory | Behavior |
| --- | --- |
| Displays | Win32 monitor and display-device enumeration supplies bounds, work areas, primary status and monitor interface IDs. Mirrored panels may share one desktop area. IDs can change with the port or driver. A port-only or absent display is **not** guessed: leave the windows alone or explicitly route them to a connected display. No mode, primary-display or topology changes. |
| Windows | Visible, titled, captioned, unowned top-level windows accessible in this desktop are matched by executable path, window class and unique title. A single window on both sides with a changed title can be selected explicitly, but not for rollback. Ambiguous, minimized, cloaked, tool, inaccessible and missing windows are not moved. Dock itself is excluded. |
| Placement | `GetWindowPlacement` / `SetWindowPlacement` restore normal geometry and normal or maximized state. Coordinates are proportional to the destination work area and bounded to fit it. Mixed DPI, minimum sizes, elevated apps, snapped layouts and apps managing their own placement can limit results. Dock does not launch apps, reopen documents, switch virtual desktops or reconstruct snap groups or z-order. |
| Sound | Core Audio lists active render and capture endpoints with available system, media and call defaults. Only the **master playback percentage** of the exact active output ID can be written, rounded to a whole percentage. Mute, default routes, input settings and per-app volumes are read-only or not collected. No microphone audio is captured. |
| Peripherals | SetupAPI lists present keyboard, mouse, HID, camera, imaging, printer, USB, USB device, ports, Bluetooth and portable-device nodes. A physical device may expose several nodes; Windows may also report internal or virtual hardware. Presence is not a connectivity or health guarantee. No pairing, enabling, driver changes or reconnection. |

Dock rescans before writing. A changed selected target or display arrangement stops the batch. It must save a new restore point before applying a snapshot; this replaces the preceding point and includes only selected windows and levels plus display context. Windows can still deny, delay or adjust individual requests. Dock checks the resulting scan and identifies skipped or unconfirmed operations. Rescan before retrying. Recovery also requires open, identifiable windows and active outputs.

## Shortcuts and data

**F5** scan · **Ctrl+S** save the reading · **Ctrl+F** inventory search · **Ctrl+B** compact sidebar · **Esc** dismiss a dialog. Switch light/dark appearance in the sidebar. Shortcuts are local to the app.

`%LOCALAPPDATA%\Rusty\Dock.WinUI` holds `desks.json`, `restore-point.json`, appearance and a session lock. Saved records are local, unencrypted and may contain sensitive window titles, executable paths, device names and IDs. Process IDs and window handles are not persisted. No screenshots, recording, uploads, account, service or startup task. If storage is unreadable, preserve the affected file and repair or move it while Dock is closed. Moving a file removes those records from the app.

## App updates

**App updates > Check for updates** compares this copy with the latest stable release on GitHub.
Turn on **Check automatically** for daily checks while the app is open and an in-app notice for each new version.
Checks are optional and off by default. They request only this app's public release address, never upload
your files or install anything. Check preferences and results are saved locally.

## Worksets and offline guide

Open **Worksets** from the sidebar or press **Ctrl+Alt+J**. Search page names,
saved worksets and the built-in guide. Press Enter to open the first matching page.
Choose **Build**, add pages in the order you use them, rearrange the steps and
save a named workset. Reopen it under **Saved** and choose a step to go there.
Press **Ctrl+Alt+J** again to pick up at the next step. A step changes the view;
it never automatically runs a command. Up to 24 worksets are stored locally in
`worksets.txt` alongside appearance settings.

## WinUI 3 and local builds

The Windows downloads use WinUI 3 and a local Rust engine. Settings and
Worksets live in `%LOCALAPPDATA%\Rusty\Dock.WinUI`, separate from the classic app.

For a framework-dependent build, use the .NET 10 SDK, Windows App Runtime 2, stable Rust
for MSVC, Visual C++ tools and the Windows SDK:

```powershell
dotnet build .\winui\RustyDock.csproj -c Release -r win-x64 -p:Platform=x64
cargo test --locked --release --manifest-path .\winui\engine\Cargo.toml
```

Open `Dock.exe` in the build output. Keep `rusty-dock-engine.exe` and
the other output files beside it. Press **Ctrl+Alt+J** for Worksets and help.

For a self-contained build, run `.\release.ps1` from the repository root.
It checks the Rust engine, publishes the WinUI project and verifies the ZIP
under `dist`. The root Cargo project also contains the classic interface.
GitHub Actions builds x64 and ARM64, checks the installers against the ZIPs,
and publishes both formats and checksums only for the PR merge at the tip of `main`.

## Build and test

Windows 10/11, stable Rust MSVC, Visual Studio C++ build tools and Windows SDK (`rc.exe`). The classic UI is the vendored `pulse_ui` using eframe/egui. Cargo resolves other dependencies from `Cargo.lock`.

```powershell
cargo test --locked
cargo clippy --locked --all-targets -- -D warnings
.\release.ps1
```

The release script supports `-Architecture x64` or `-Architecture arm64` with matching toolchains and writes to `dist`. Tests use synthetic inventories and a fake desktop adapter; they never move windows or touch the live audio system.

### Build the Windows installer

From the repository root in PowerShell 7.3 or later, with the .NET 10 SDK:

```powershell
.\release.ps1 -Architecture x64
.\installer\build.ps1 -Architecture x64
```

Use `arm64` in both commands for Windows on Arm. The installer script restores WiX 5.0.2
in a temporary folder and checks every installed file against the ZIP before writing
the MSI to `dist`.
