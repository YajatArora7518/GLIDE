# Contributing to Glide

Thanks for helping improve **Glide**!

## Development Setup

### Prerequisites
- Windows 10 (build 19041+) or Windows 11 (x64)
- [.NET 8.0 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
- *(Optional)* [Inno Setup 6](https://jrsoftware.org/isinfo.php) to compile the Windows installer locally
- A [Gemini API key](https://aistudio.google.com/apikey) for runtime testing

### Build & Run
```powershell
# Restore and build Release
dotnet build Glide.sln -c Release

# Launch Glide
.\GLIDE\bin\Release\net8.0-windows10.0.19041.0\Glide.exe

# Launch without overlays/hooks (safe mode)
.\GLIDE\bin\Release\net8.0-windows10.0.19041.0\Glide.exe --safe-mode
```

### Local Release Packaging
```powershell
powershell -ExecutionPolicy Bypass -File packaging\build-release.ps1
```
Outputs are written to `artifacts/` (gitignored):
- `Glide-v<version>-win-x64-portable.zip`
- `Glide-Setup-v<version>-win-x64.exe` *(if Inno Setup 6 is installed)*
- `SHA256SUMS.txt`

## Pull Request Guidelines
1. Fork the repo and create a descriptive branch (`feat/...`, `fix/...`, `docs/...`).
2. Keep changes focused and verify `dotnet build Glide.sln -c Release` succeeds cleanly.
3. Never commit API keys, `settings.json`, `trace.jsonl`, or built binaries from `artifacts/`.
4. Open a pull request describing what changed, why, and how you tested it.

## Cutting a Release
1. Update `<Version>` in `GLIDE/Glide.Windows.csproj` (and keep `GLIDE/app.manifest` / `CHANGELOG.md` in sync).
2. Commit and push to `main`.
3. Create and push a version tag:
   ```powershell
   git tag v1.0.1
   git push origin v1.0.1
   ```
GitHub Actions automatically builds the Windows installer and portable ZIP, generates `SHA256SUMS.txt`, and publishes them to **GitHub Releases**.
