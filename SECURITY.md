# Security Policy

## Supported Versions

| Version | Supported |
|---|---|
| `1.0.x` (latest release) | :white_check_mark: |

## Reporting a Vulnerability

If you discover a security vulnerability in **Glide**, please **do not** open a public issue containing exploit details or credentials.

Instead, report it privately via [GitHub Security Advisories](https://github.com/YajatArora7518/GLIDE/security/advisories/new) with:
- A clear description of the issue and its potential impact
- Steps to reproduce or a proof of concept
- Affected Glide version and Windows build

We will acknowledge reports and work toward a fix promptly.

## Security & Privacy Architecture

- **Credential Storage:** Gemini API keys are stored encrypted in **Windows Credential Manager**—never committed to source code or written to logs.
- **Safety Boundaries:** Shopping cart macros stop at the cart (never place orders or process payments), Gmail macros create drafts only (never auto-send), and sensitive actions show an Allow/Deny pill confirmation prompt.
- **Screen Capture Exclusion:** Glide overlays are excluded from AI screen captures.
- **Emergency Kill Switch:** Press `Ctrl + Alt + Shift + Esc` *(fallback: `Ctrl + Alt + Shift + F12`)* at any time to immediately disable overlays and global hooks.
- **Safe Mode:** Run `Glide.exe --safe-mode` to open the dashboard and tray menu without overlays or global hooks.
