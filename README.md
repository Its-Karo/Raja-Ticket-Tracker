<div align="center">

<img src="src/KaroRail.Web/wwwroot/favicon.svg" width="84" height="84" alt="KaroRail Logo" />

# KaroRail — Raja Ticket Tracker

**Real-time Raja train ticket & cancellation monitor for Windows, Linux, and Android.**  
Built with `.NET 10`, `ASP.NET Core SignalR`, `WebView2`, and `.NET MAUI Blazor Hybrid`.

[![License: MIT](https://img.shields.io/badge/License-MIT-blue.svg)](LICENSE)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4.svg)](https://dotnet.microsoft.com/)
[![Platforms](https://img.shields.io/badge/Platforms-Windows%20%7C%20Linux%20%7C%20Android-0891B2.svg)](#installation--usage)

</div>

---

## Overview

**KaroRail** continuously monitors [raja.ir](https://www.raja.ir) for seat cancellations on your selected routes, dates (Jalali/Shamsi), passenger counts, and wagon types. The moment seats open up, KaroRail alerts you through:

- **Native Alarm & Notifications** (Windows System Tray chime + balloon, Android high-priority alarm notification + vibration)
- **Instant Buy Link** (optional auto-open of the Raja checkout search URL in your browser)
- **Telegram Alerts** (direct Telegram Bot API or custom Cloudflare Worker / HTTP proxy)
- **Real-Time Dashboard** (live seat counts, latency telemetry, seat delta badges, and activity logs over SignalR)

> **Note:** KaroRail is a monitoring & alerting tool only — it never bypasses banking OTP or automates payment. It brings you to the checkout page within seconds of a cancellation.

---

## Key Features

- **High-Accuracy Monitoring Engine (`KaroRail.Core`)**
  - **Grouped Queries & Pacing:** Deduplicates tracked trains sharing `(Origin, Destination, Date, Passengers, TicketType)` into a single API request and enforces a minimum 3-second inter-group gap to minimize rate-limit risk.
  - **Two-Tier Train Matching:** Matches trains primarily by `TrainKey` (`Number|ExitTime|WagonType`), with fallback matching on `(TrainNumber, WagonType)` if Raja adjusts departure times slightly.
  - **Auto-Expiry (Iran Time `UTC+03:30`):** Automatically expires trains whose departure time has passed so quota is never wasted on departed trips.
  - **Transient Fault Tolerance & Adaptive Backoff:** Tolerates single transient network glitches before flagging `Error`, refreshes expired Raja frontend credentials automatically, and backs off adaptively on `429` / rate-limit responses.
  - **Optional Double-Check Confirmation:** Enable *Two-Step Confirmation* in Settings to require 2 consecutive positive polls before triggering an alarm, eliminating ghost cancellations.
- **Bespoke RTL Persian UI & Live Telemetry**
  - Built with bundled `Vazirmatn` typography, `tabular-nums` alignment, automatic Light/Dark/System themes, recent-route chips, Jalali calendar picker, and instant results filtering/sorting.
- **Cross-Platform Coverage**
  - **Windows Desktop (`KaroRail.Desktop`):** WinForms + Edge WebView2 host with dynamic System Tray icon (`K`-rail monogram reflecting Watching / Paused / Error / Alert states), single-instance activation, and optional Windows auto-start.
  - **Linux & Server (`KaroRail.Web`):** Cross-platform Kestrel + SignalR dashboard with CLI flags (`--open`, `--headless`, `--port`, `--host`) and a ready-to-use `systemd` unit for 24/7 VPS monitoring.
  - **Android (`KaroRail.Mobile`):** .NET MAUI Blazor Hybrid app with foreground monitoring service, silent-mode alarm bypass option, and portable `settings.json` import/export.

---

## Project Structure

```text
KaroRail.slnx
├── src/
│   ├── KaroRail.Core/       # Domain models, Raja crypto/API client, Jalali calendar, WatcherEngine
│   ├── KaroRail.Web/        # ASP.NET Core Minimal API, SignalR hub, Web UI & Linux CLI host
│   ├── KaroRail.Desktop/    # Windows Tray + WebView2 desktop application
│   └── KaroRail.Mobile/     # .NET MAUI Blazor Hybrid Android application
├── tests/
│   └── KaroRail.Core.Tests/ # xUnit unit and Web API integration tests
├── scripts/
│   ├── run-windows.bat      # Build & launch Windows Desktop app
│   ├── run-linux.sh         # Run Web dashboard on Linux and open browser
│   ├── build-linux.sh       # Publish self-contained Linux binary (linux-x64 / linux-arm64)
│   ├── build-android-apk.bat# Build Android Release APK
│   └── karorail.service     # Sample systemd unit for 24/7 Linux servers
├── station.json             # Embedded Raja station directory
├── LICENSE                  # MIT License
└── README.md
```

---

## Installation & Usage

### Prerequisites

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- **Windows Desktop:** Microsoft Edge WebView2 Runtime (pre-installed on Windows 10/11)
- **Android Build:** .NET MAUI Android workload (`dotnet workload install maui-android`)

---

### 1. Windows (Desktop + System Tray)

Double-click `scripts/run-windows.bat` or run from terminal:

```powershell
dotnet run --project src/KaroRail.Desktop/KaroRail.Desktop.csproj -c Release
```

Closing the window minimizes KaroRail to the System Tray so background monitoring continues uninterrupted.

---

### 2. Linux (Desktop Browser or 24/7 Headless Server)

**Run locally and auto-open your browser:**

```bash
chmod +x scripts/run-linux.sh scripts/build-linux.sh
./scripts/run-linux.sh
```

**CLI options (`KaroRail.Web`):**

```bash
dotnet run --project src/KaroRail.Web/KaroRail.Web.csproj -c Release -- --help
```

| Flag | Description |
|---|---|
| `-p, --port <port>` | Listen port (default: `5055`) |
| `--host <ip>` | Bind host (default: `127.0.0.1`, use `0.0.0.0` for LAN access) |
| `--open` | Open the dashboard in your default browser |
| `--headless` | Run in server/daemon mode without launching a browser |

**Publish a standalone Linux binary & run with `systemd`:**

```bash
./scripts/build-linux.sh linux-x64
sudo mkdir -p /opt/karorail
sudo cp publish/linux-x64/* /opt/karorail/
sudo cp scripts/karorail.service /etc/systemd/system/
sudo systemctl enable --now karorail
```

---

### 3. Android (APK)

```bat
scripts\build-android-apk.bat
```

The signed/release APK will be generated inside `src/KaroRail.Mobile/bin/Release/net10.0-android/publish/`.  
For reliable 24/7 background polling on Android, enable notification permission and exempt KaroRail from battery optimization inside the **Settings** tab.

---

## Telegram Setup (Optional)

All Telegram fields are empty by default. To enable remote alerts:

1. Message [@BotFather](https://t.me/BotFather) on Telegram and run `/newbot` to obtain your **Bot Token**.
2. Send any message to your new bot, then fetch your **Chat ID** via `https://api.telegram.org/bot<YOUR_TOKEN>/getUpdates`.
3. Open **Settings** in KaroRail and enter **Bot Token** and **Chat ID**.
4. *(Optional, if `api.telegram.org` is unreachable from your network)* Either provide a **Telegram Proxy** (`http://127.0.0.1:10809`) or deploy a simple Cloudflare Worker relay and paste its URL into **API / Cloudflare Gateway URL**.

---

## Running Tests

```bash
dotnet test tests/KaroRail.Core.Tests/KaroRail.Core.Tests.csproj
```

---

## License & Author

Developed by **Karo** ([github.com/Its-Karo](https://github.com/Its-Karo))  
Repository: [https://github.com/Its-Karo/Raja-Ticket-Tracker](https://github.com/Its-Karo/Raja-Ticket-Tracker)  
Licensed under the **MIT License** — see [LICENSE](LICENSE) for full text.
