![Rusty Dock](docs/images/banner.svg)

# Rusty Dock

Compare your current Windows desk with a named snapshot. For example, save the layout of a laptop, second screen, headphones and drawing tablet before unplugging the laptop. On return, check what's present and choose which window placements or playback levels to restore.

[Download the latest Windows release](https://github.com/rusty-win-tools/Dock/releases/latest) · Extract the ZIP and run `Dock.exe` as your normal user.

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

`%LOCALAPPDATA%\Dock` holds `desks.json`, `restore-point.json`, appearance and a session lock. Saved records are local, unencrypted and may contain sensitive window titles, executable paths, device names and IDs. Process IDs and window handles are not persisted. No screenshots, recording, uploads, account, service or startup task. If storage is unreadable, preserve the affected file and repair or move it while Dock is closed. Moving a file removes those records from the app.

## Build and test

Windows 10/11, stable Rust MSVC, Visual Studio C++ build tools and Windows SDK (`rc.exe`). The UI is the vendored `pulse_ui` using eframe/egui. Cargo resolves other dependencies from `Cargo.lock`.

```powershell
cargo test --locked
cargo clippy --locked --all-targets -- -D warnings
.\release.ps1
```

The release script supports `-Architecture x64` or `-Architecture arm64` with matching toolchains and writes to `dist`. Tests use synthetic inventories and a fake desktop adapter; they never move windows or touch the live audio system.
