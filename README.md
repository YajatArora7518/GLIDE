<div align="center">
  <img src="GLIDE/Resources/glide-logo.png" width="96" alt="Glide logo" />
  <h1>glide.</h1>
  <p><strong>Your desktop, in motion.</strong></p>
  <p><code>VOICE · VISION · ACTION</code> · Native Windows AI Desktop Companion</p>

  <p>
    <a href="https://github.com/YajatArora7518/GLIDE/releases/latest">
      <img src="https://img.shields.io/github/v/release/YajatArora7518/GLIDE?style=flat-square&color=1f6feb" alt="Latest Release" />
    </a>
    <a href="https://github.com/YajatArora7518/GLIDE/actions/workflows/ci.yml">
      <img src="https://img.shields.io/github/actions/workflow/status/YajatArora7518/GLIDE/ci.yml?branch=main&style=flat-square&label=build" alt="Build Status" />
    </a>
    <img src="https://img.shields.io/badge/platform-Windows%2010%2F11%20(x64)-0078D6?style=flat-square&logo=windows&logoColor=white" alt="Platform" />
    <img src="https://img.shields.io/badge/.NET-8.0-512BD4?style=flat-square&logo=dotnet&logoColor=white" alt=".NET 8.0" />
    <a href="LICENSE">
      <img src="https://img.shields.io/badge/license-MIT-2ea44f?style=flat-square" alt="MIT License" />
    </a>
  </p>

  <p>
    <a href="#download"><strong>Download</strong></a> ·
    <a href="#key-features">Features</a> ·
    <a href="#controls--shortcuts">Shortcuts</a> ·
    <a href="#build-from-source">Build</a> ·
    <a href="#privacy--safety">Privacy & Safety</a> ·
    <a href="CONTRIBUTING.md">Contributing</a>
  </p>
</div>

---

A native Windows desktop AI companion powered by **Gemini Live**, hardware-accelerated **Direct3D 11 / Direct2D / DirectComposition** overlays (refresh-rate-matched up to **144 Hz+**), real-time **English, Hindi, and Hinglish** voice interaction, and **Windows UI Automation** computer control.

---

## Download

**[Get the latest release for Windows (x64) →](https://github.com/YajatArora7518/GLIDE/releases/latest)**

No .NET SDK is required for either download—both are fully self-contained for **Windows 10 (build 19041+) and Windows 11 (x64)**.

| Package | File | Best For |
|---|---|---|
| **Windows Installer** *(recommended)* | `Glide-Setup-v*-win-x64.exe` | Standard install with Start Menu shortcut, optional Desktop icon, and clean uninstall |
| **Portable ZIP** | `Glide-v*-win-x64-portable.zip` | Extract anywhere and run `Glide.exe` directly without installing |
| **Checksums** | `SHA256SUMS.txt` | Verify download integrity with `Get-FileHash -Algorithm SHA256` |

> **Windows SmartScreen:** Because builds are not yet code-signed, Windows may show an "unfamiliar app" prompt. Confirm the file came from the official [Releases page](https://github.com/YajatArora7518/GLIDE/releases/latest) and verify its hash against `SHA256SUMS.txt`.

### First Launch
1. Generate a free API key at [Google AI Studio](https://aistudio.google.com/apikey).
2. Open the **Connection** tab in the Glide dashboard, paste your key, and click **Save key** *(stored encrypted in Windows Credential Manager)*.
3. Pick your companion in **Character** and voice in **Voice**.
4. Hold **`Alt + Space`** to speak, or tap **`Alt + Space`** for hands-free mode.

---

## Key Features

- **14 Animated Desktop Companions:** Transparent-background companions with 11 state-driven animations (`Idle`, `Connecting`, `Listening`, `Thinking`, `Looking`, `Working`, `Speaking`, `Done`, `Error`, `Reconnecting`, `Cancelled`).
- **Interactive Character Flight & Clicks:** The active companion lifts off from the floating pill, flies onto the target UI control, bounces to click with pixel ripples and target highlight, and glides back smoothly.
- **144+ Hz GPU Overlays:** Hardware-accelerated DirectComposition overlays with true Win32 `WS_EX_TRANSPARENT` click-through across transparent areas, draggable multi-monitor positioning, and exclusion from AI screen captures.
- **Full-Duplex Voice & Audio:** Push-to-talk (`Alt + Space`), hands-free mode, optional wake word (`"Hey Glide"`), custom stop words, acoustic barge-in interruption, 8 selectable Gemini Live voices with character presets, WASAPI device selection, and noise suppression.
- **Screen Reading & Desktop Automation:**
  - **Window Management:** Graceful `WM_CLOSE`, close tab, minimize, maximize, restore, show desktop, 12 snap layouts, and simultaneous multi-window arrangement (`arrange_windows`) with named Chrome profile support.
  - **Power Moves:** One-step search across 20+ sites, multi-item grocery cart filling (`Flipkart Minutes`, `Flipkart`, `Amazon`, `Amazon Fresh`, `Blinkit`, `Zepto` — stops at cart, never orders/pays), link harvesting to clipboard, Gmail draft creation (never auto-sends), YouTube commenting (with confirmation prompt), and Google Flights lookup.
  - **Visual Media Verification:** Verifies video/audio Play & Pause states directly via player controls and frame motion checks.
  - **Windows System Controls:** Master volume (`0–100%`), mute/unmute, Windows Dark/Light mode toggle, battery status, and screen lock.
  - **Contextual Screen Help:** Explains visible UI, documents, coding errors, and highlighted text (`read_selection` / `read_page` / `look`).
- **7-Page Native Dashboard:** **Home**, **Character**, **Voice**, **Talking**, **Activity**, **Connection**, and **Settings** — with live progress, safe task retry, token/INR usage analytics, and local execution trace logs.

<details>
<summary><strong>View all 14 supported companions</strong></summary>

<br>

| Category | Companions |
|---|---|
| Marvel | Iron Man, Doctor Doom |
| Sports | Virat Kohli, Lionel Messi, Cristiano Ronaldo |
| Anime | Doraemon, Shinchan |
| BTS | RM, Jin, Suga, J-Hope, Jimin, V, Jungkook |

</details>

---

## Controls & Shortcuts

| Control | Behavior |
|---|---|
| `Alt + Space` *(Hold)* | Push-to-talk *(also configurable to `Ctrl + Alt + Space`, `Shift + Alt + Space`, `Ctrl + Shift + Space`, or `Alt + D`)* |
| `Alt + Space` *(Tap)* | Toggle hands-free listening / immediately interrupt active playback or task |
| `Ctrl + Alt + Shift + Esc` | Emergency kill switch: disables overlays and unregisters global hooks immediately *(fallback: `Ctrl + Alt + Shift + F12`)* |
| **Wake Phrase** | `"Hey Glide"` when wake-word activation is enabled *(customizable in **Talking**)* |
| **Stop Words** | Say `"bas"`, `"stop listening"`, `"ruko"`, `"ab mat suno"`, or `"bye"` *(customizable in **Talking**)* |
| **Character Pill** | Click character to toggle listening; drag anywhere on screen to reposition *(reset via System Tray)* |

---

## Privacy & Safety

- **Encrypted Credentials:** Gemini API keys are stored in **Windows Credential Manager**—never committed to source code or written to logs.
- **No Unwanted Actions:** Shopping cart macros stop at the cart, Gmail macros create drafts only, and sensitive actions require Allow/Deny confirmation on the floating pill.
- **Screen-Capture Exclusion:** Glide overlays are excluded from AI screen captures.
- **Safe Mode:** Launch `Glide.exe --safe-mode` to open the dashboard and System Tray without overlays or global hooks.
- See [SECURITY.md](SECURITY.md) for responsible vulnerability reporting.

---

## Build From Source

**Requirements:** Windows 10 (build 19041+) or Windows 11 (x64) · [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

```powershell
# 1. Restore NuGet packages & build the Release executable
dotnet build Glide.sln -c Release

# 2. Launch Glide
.\GLIDE\bin\Release\net8.0-windows10.0.19041.0\Glide.exe

# Safe mode (no overlays or global hooks)
.\GLIDE\bin\Release\net8.0-windows10.0.19041.0\Glide.exe --safe-mode
```

### Package Windows Installer & Portable ZIP
```powershell
powershell -ExecutionPolicy Bypass -File packaging\build-release.ps1
```
Outputs are written to `artifacts/` (gitignored): `Glide-v<version>-win-x64-portable.zip`, `Glide-Setup-v<version>-win-x64.exe` *(requires Inno Setup 6)*, and `SHA256SUMS.txt`.

---

<details>
<summary><strong>Project Structure</strong></summary>

```text
├── .github/
│   ├── ISSUE_TEMPLATE/                    # Bug report & feature request YAML forms
│   ├── PULL_REQUEST_TEMPLATE.md           # PR checklist
│   └── workflows/
│       ├── ci.yml                         # Windows Release build check on main / PRs
│       └── release.yml                    # Automated Windows installer + ZIP GitHub Releases
├── packaging/
│   ├── Glide.iss                          # Inno Setup 6 Windows installer script
│   └── build-release.ps1                  # Self-contained publish, ZIP, installer & checksums
├── Glide.sln                              # Visual Studio / .NET 8 solution file
├── LICENSE                                # MIT License
├── CHANGELOG.md                           # Version history
├── CONTRIBUTING.md                        # Development & release guide
├── SECURITY.md                            # Security policy & privacy architecture
└── GLIDE/
    ├── Glide.Windows.csproj               # Project configuration & NuGet dependencies (outputs Glide.exe)
    ├── App.xaml / App.xaml.cs             # App lifecycle, System Tray menu, fail-safe & hotkey startup
    ├── app.manifest                       # Windows DPI & compatibility manifest
    ├── Audio/                             # WASAPI audio engine, voice previews & wake-word listener
    ├── Automation/                        # UIA, input synthesis, window manager, macros & tools
    ├── Core/                              # Settings, Credential Manager, hotkeys, memory & logs
    ├── Live/                              # Gemini Live WebSocket client, state machine & skin catalog
    ├── Overlay/                           # 144 Hz Direct3D 11 / Direct2D / DirectComposition overlays
    ├── UI/                                # 7-page dark native WPF dashboard
    └── Resources/                         # App icon, brand logo & 14 character skin assets
```

</details>

---

## Tech Stack

| Component | Package / Technology | Version |
|---|---|---|
| Runtime & UI | `.NET 8.0` (`net8.0-windows10.0.19041.0`) — WPF & Windows Forms | `8.0` |
| Hardware GPU Overlays | `Vortice.Direct3D11`, `Vortice.Direct2D1`, `Vortice.DirectComposition` | `3.6.2` |
| Audio Capture & Output | `NAudio` | `2.2.1` |
| Wake-Word / Speech | `System.Speech` | `8.0.0` |
| Installer Packaging | Inno Setup 6 (`packaging/Glide.iss`) | `6.x` |
| Automation & AI | Windows UI Automation (`UIA`), Win32 APIs, Google Gemini Live WebSocket API | — |

---

## Contributing & License

Contributions, bug reports, and feature requests are welcome! See [CONTRIBUTING.md](CONTRIBUTING.md) and [CHANGELOG.md](CHANGELOG.md).

Released under the [MIT License](LICENSE) · Created by **Yajat Arora**.
