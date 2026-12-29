# Changelog

All notable changes to **Glide** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.0.0] - 2026-12-29

### Added
- Native Windows 10/11 (x64) desktop AI companion powered by **Gemini Live** (`net8.0-windows10.0.19041.0`).
- **14 animated companions** with 11 state-driven animations (`Iron Man`, `Doctor Doom`, `Virat Kohli`, `Lionel Messi`, `Cristiano Ronaldo`, `Doraemon`, `Shinchan`, and all 7 `BTS` members).
- Hardware-accelerated **Direct3D 11 / Direct2D / DirectComposition** click-through overlays (144 Hz+ refresh-rate matched) with flying character click animations.
- Full-duplex **English, Hindi, and Hinglish** voice interaction with push-to-talk (`Alt + Space`), hands-free mode, wake-word activation (`"Hey Glide"`), stop words, acoustic barge-in, and 8 selectable voices.
- Windows UI Automation desktop control, graceful window management (12 snap layouts, multi-window arrangement), media playback verification, system controls, and power-move macros.
- **7-page native WPF dashboard** (`Home`, `Character`, `Voice`, `Talking`, `Activity`, `Connection`, `Settings`) with token/cost tracking and local diagnostics logs.
- Encrypted API key storage in **Windows Credential Manager**, Allow/Deny confirmation prompts for sensitive actions, `--safe-mode`, System Tray controls, and `Ctrl + Alt + Shift + Esc` emergency kill switch.
- Automated Windows release packaging (`packaging/Glide.iss`, `packaging/build-release.ps1`) and GitHub Actions release workflow producing:
  - `Glide-Setup-v1.0.0-win-x64.exe` (Inno Setup Windows Installer)
  - `Glide-v1.0.0-win-x64-portable.zip` (Portable archive)
  - `SHA256SUMS.txt` (SHA-256 verification checksums)

[1.0.0]: https://github.com/YajatArora7518/GLIDE/releases/tag/v1.0.0
