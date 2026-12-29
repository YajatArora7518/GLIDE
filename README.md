<div align="center">
  <img src="GLIDE/Resources/glide-logo.png" width="96" alt="Glide logo" />
  <h1>glide.</h1>
  <p><strong>Your desktop, in motion.</strong></p>
  <p><code>VOICE · VISION · ACTION</code> · AI Desktop Agent · <a href="https://github.com/YajatArora7518/GLIDE">github.com/YajatArora7518/GLIDE</a></p>
</div>

---

A native Windows desktop AI companion powered by **Gemini Live**, hardware-accelerated **Direct3D 11 / Direct2D / DirectComposition** overlays (refresh-rate-matched up to **144 Hz+**), real-time **English, Hindi, and Hinglish** voice interaction, and **Windows UI Automation** computer control.

---

## Download

**[Download the latest release for Windows (x64)](https://github.com/YajatArora7518/GLIDE/releases/latest)**

Under **Assets**, choose one of these downloads (no .NET SDK required):

- **Windows Installer (`.exe`)** — Download `Glide-Setup-v*-win-x64.exe` and run it to install Glide.
- **Portable ZIP (`.zip`)** — Download `Glide-v*-win-x64-portable.zip`, extract the entire folder, and run `Glide.exe`.

Glide supports Windows 10 (build 19041 or newer) and Windows 11.

**Windows SmartScreen** may warn about an unfamiliar app. Check that you downloaded it from the official Glide release page and compare its SHA-256 hash with `SHA256SUMS.txt` before running it.

**First launch** — Get a [Gemini API key from Google AI Studio](https://aistudio.google.com/apikey). Open **Connection** in the Glide dashboard, paste your key, and click **Save key**.

---

## Key Features

- **14 Desktop Companions:** Switch anytime between **Iron Man**, **Doctor Doom**, **Virat Kohli**, **Lionel Messi**, **Cristiano Ronaldo**, **Doraemon**, **Shinchan**, **RM (BTS)**, **Jin (BTS)**, **Suga (BTS)**, **J-Hope (BTS)**, **Jimin (BTS)**, **V (BTS)**, and **Jungkook (BTS)** — rendered cleanly with transparent backgrounds and 11 state-driven animations (`Idle`, `Connecting`, `Listening`, `Thinking`, `Looking`, `Working`, `Speaking`, `Done`, `Error`, `Reconnecting`, `Cancelled`).
- **Interactive Character Flight & Clicks:** When clicking UI controls, buttons, links, or playing/pausing videos, the active animated character lifts off from the top floating pill, flies across the screen onto the target element, bounces to click with pixel ripples and target highlight, and glides smoothly back to its pill slot.
- **144+ Hz GPU Overlays:** Hardware-accelerated DirectComposition overlays with true Win32 `WS_EX_TRANSPARENT` click-through across transparent areas, draggable multi-monitor positioning, and exclusion from AI screen captures.
- **Full-Duplex Voice & Audio:** Hold push-to-talk (`Alt + Space` default) or tap for hands-free mode, optional wake-word activation (`"Hey Glide"`), custom stop words, acoustic barge-in interruption, 8 selectable Gemini Live voices with character presets, WASAPI microphone/speaker device selection, background noise suppression, and live voice interruption testing.
- **Screen Reading & Desktop Automation:**
  - **Window Management:** Graceful `WM_CLOSE` (preserving unsaved-work prompts), close tab, minimize, maximize, restore, show desktop, 12 snap layouts, and simultaneous multi-window arrangement (`arrange_windows`) with named Chrome profile support.
  - **Power Moves:** One-step search across 20+ sites, multi-item grocery cart filling (`Flipkart Minutes`, `Flipkart`, `Amazon`, `Amazon Fresh`, `Blinkit`, `Zepto` — stops at cart, never orders/pays), link harvesting to clipboard, Gmail draft creation (never auto-sends), YouTube commenting (with confirmation prompt), and Google Flights lookup.
  - **Visual Media Verification:** Verifies video/audio Play & Pause states directly via player controls and frame motion checks.
  - **Windows System Controls:** Master volume (`0–100%`), mute/unmute, Windows Dark/Light mode toggle, battery status, and screen lock.
  - **Contextual Screen Help:** Explains visible UI, documents, coding errors, and highlighted text (`read_selection` / `read_page` / `look`).
- **7-Page Native Dashboard:** **Home**, **Character**, **Voice**, **Talking**, **Activity**, **Connection**, and **Settings** — with live progress, safe task retry, token/INR usage analytics, and local execution trace logs.
- **Privacy, Safety & Fail-Safe Controls:** API key stored encrypted in Windows Credential Manager (never in source or logs), opt-in persistent memory with secret filtering, Allow/Deny pill confirmation for sensitive actions, `--safe-mode` launch flag, System Tray menu, and `Ctrl + Alt + Shift + Esc` emergency overlay kill switch.

---

## Requirements

- **Operating System:** Windows 10 (build 19041 or newer) or Windows 11 (x64)
- **SDK:** [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) (`net8.0-windows10.0.19041.0`)
- **Gemini API Key:** Generate an API key from [Google AI Studio](https://aistudio.google.com/apikey)

---

## Build & Quick Start

Run the following commands from the root project folder (`Glide.sln`):

```powershell
# 1. Restore NuGet packages & build the Release executable
dotnet build Glide.sln -c Release

# 2. Launch Glide
.\GLIDE\bin\Release\net8.0-windows10.0.19041.0\Glide.exe
```

**First-Time Setup:**
1. Open the **Connection** tab in the Glide dashboard.
2. Paste your Gemini API key and click **Save key** (stored securely in Windows Credential Manager).
3. Choose your preferred companion in **Character** and voice in **Voice**.
4. Press and hold **`Alt + Space`** to speak — or tap **`Alt + Space`** for hands-free mode.

**Safe Mode** (opens dashboard and system tray without overlays or global hooks):

```powershell
.\GLIDE\bin\Release\net8.0-windows10.0.19041.0\Glide.exe --safe-mode
```

---

## Controls & Shortcuts

| Control | Behavior |
|---|---|
| `Alt + Space` *(Hold)* | Push-to-talk (also configurable to `Ctrl + Alt + Space`, `Shift + Alt + Space`, `Ctrl + Shift + Space`, or `Alt + D`) |
| `Alt + Space` *(Tap)* | Toggle hands-free listening / immediately interrupt active playback or task |
| `Ctrl + Alt + Shift + Esc` | Emergency kill switch: disables overlays and unregisters global hooks immediately *(fallback: `Ctrl + Alt + Shift + F12`)* |
| **Wake Phrase** | `"Hey Glide"` when wake-word activation is enabled (customizable in **Talking**) |
| **Stop Words** | Say `"bas"`, `"stop listening"`, `"ruko"`, `"ab mat suno"`, or `"bye"` (customizable in **Talking**) |
| **Character Pill** | Click character to toggle listening; drag anywhere on screen to reposition (reset via System Tray) |

---

## Project Structure

```text
├── Glide.sln                              # Visual Studio / .NET 8 solution file
├── .gitignore                             # Excludes bin/, obj/, IDE caches, logs, and local state
├── README.md                              # Project documentation
└── GLIDE/
    ├── Glide.Windows.csproj               # Project configuration & NuGet dependencies (outputs Glide.exe)
    ├── App.xaml / App.xaml.cs             # App lifecycle, System Tray menu, fail-safe & hotkey startup
    ├── app.manifest                       # Windows DPI & compatibility manifest
    ├── Audio/
    │   ├── AudioEngine.cs                 # WASAPI 16kHz mic capture, 24kHz playback, noise gate & barge-in
    │   ├── VoicePreviewService.cs         # Character-specific sample voice lines
    │   └── WakeWordListener.cs            # Optional hands-free wake-word detection
    ├── Automation/
    │   ├── AppsManager.cs                 # Windows app aliases, Start Menu launcher & 20+ search URLs
    │   ├── InputSender.cs                 # Mouse/keyboard synthesis & manual takeover detection
    │   ├── Macros.cs                      # Shopping cart, link harvester, Gmail draft & YouTube power moves
    │   ├── MotionChecker.cs               # Screen-verified video/media playback & animated click arrival
    │   ├── ScreenCapture.cs               # Multi-monitor VirtualScreen bounds & capture exclusion
    │   ├── Tools.cs                       # Gemini Live function declarations & cancellable tool dispatcher
    │   ├── UiaHelper.cs                   # Windows UI Automation tree scanning & target activation
    │   └── WindowManager.cs               # Graceful WM_CLOSE, 12 snap layouts, Chrome profiles & SystemTools
    ├── Core/
    │   ├── AppSettings.cs                 # Thread-safe local JSON settings
    │   ├── CredentialStore.cs             # Encrypted Gemini API key storage via Windows Credential Manager
    │   ├── HotKeyManager.cs               # Win32 RegisterHotKey + non-blocking key-up hook
    │   ├── MainDispatcher.cs              # Dedicated MTA UIA worker preventing UI Dispatcher freezes
    │   ├── MemoryStore.cs                 # Opt-in persistent preferences with sensitive-data filter
    │   ├── TraceLog.cs                    # Local diagnostics JSONL logger
    │   └── UsageStore.cs                  # Daily token & estimated cost analytics
    ├── Live/
    │   ├── LiveClient.cs                  # Gemini Live WebSocket client & tool-call stream handler
    │   ├── SessionController.cs           # 11-state synchronized voice/task/overlay state machine
    │   └── SkinCatalog.cs                 # Registry & metadata for all 14 approved companions
    ├── Overlay/
    │   ├── CursorOverlayWindow.cs         # 144 Hz virtual-desktop overlay for flying character & click effects
    │   ├── D2DCharacterRenderer.cs        # Direct2D renderer for character rigs, miniatures & ripples
    │   ├── GpuSurfaceHost.cs              # Direct3D 11 + DirectComposition layered click-through host
    │   └── PillOverlayWindow.cs           # Floating companion pill, waveforms, progress & confirmations
    ├── UI/
    │   ├── DashboardWindow.xaml(.cs)      # 7-page dark native WPF dashboard
    │   └── WpfCharacterView.cs            # Smooth dashboard character preview renderer
    └── Resources/
        ├── AppIcon.ico                    # Multi-resolution Glide Windows icon (16–256 px)
        ├── glide-logo.png                 # Transparent 512×512 Glide brand logo
        ├── glide-logo.svg                 # Master SVG Glide brand logo
        └── skins/                         # 14 transparent character PNGs + iron.json & doom.json rigs
```

---

## Tech Stack & Dependencies

| Component | Package / Technology | Version |
|---|---|---|
| Runtime & UI | `.NET 8.0` (`net8.0-windows10.0.19041.0`) — WPF & Windows Forms | `8.0` |
| Hardware GPU Overlays | `Vortice.Direct3D11`, `Vortice.Direct2D1`, `Vortice.DirectComposition` | `3.6.2` |
| Audio Capture & Output | `NAudio` | `2.2.1` |
| Wake-Word / Speech | `System.Speech` | `8.0.0` |
| Automation & AI | Windows UI Automation (`UIA`), Win32 APIs, Google Gemini Live WebSocket API | — |

---

## Author

Created by **Yajat Arora**.
