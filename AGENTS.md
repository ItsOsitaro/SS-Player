# AGENTS.md — SS Player (C# + WinUI 3 + libmpv)

Strict project rules. Keep these in mind for the entire session and all future work in this repo.

## App Identity
- **App Name:** `SS Player`
- **Project file:** `SSPlayer.csproj`
- Goal: ultra-fast, native Windows video player (`.exe`) akin to PotPlayer / KMPlayer.
- Architecture: **C# .NET 8 + WinUI 3 (Windows App SDK 1.6) + libmpv-2.dll P/Invoke**

## Environment (Windows)
- Build command: `dotnet build -c Debug -p:Platform=x64`
- Release command: `dotnet build -c Release -p:Platform=x64`
- Runtime: `net8.0-windows10.0.19041.0`
- Platform: `x64` only
- **Unpackaged** deployment (`WindowsPackageType=None`, `WindowsAppSDKSelfContained=true`)

## Tech Stack (Exact Versions)
- `.NET 8` SDK (`net8.0-windows10.0.19041.0`)
- `Microsoft.WindowsAppSDK 1.6.250205002` — WinUI 3
- `Microsoft.Windows.SDK.BuildTools 10.0.26100.1742`
- `CommunityToolkit.Mvvm 8.3.2` — ObservableObject, RelayCommand

## Project Structure
```
SSPlayer.csproj
app.manifest
App.xaml / App.xaml.cs           ← WinUI 3 app entry point
MainWindow.xaml / .cs            ← Main window: TitleBar + VideoViewport + ControlBar + Drawer
Mpv/
  MpvEngine.cs                   ← P/Invoke wrapper for libmpv-2.dll
Models/
  Bookmark.cs                    ← Resume position bookmark model
  CustomBookmark.cs              ← User timestamp bookmark model
  MediaTrack.cs                  ← Audio/Subtitle track metadata
  PlaylistItem.cs                ← Playlist entry model
Services/
  BookmarkService.cs             ← Thread-safe bookmarks persistence
  PlaylistService.cs             ← Playlist & IPTV m3u/m3u8 parser
  SubtitleService.cs             ← Dual subtitles & Persian/RTL engine
  AudioService.cs                ← Audio tracks & 10-band graphic EQ
ViewModels/
  MainViewModel.cs               ← MVVM ViewModel
Helpers/
  Win32Interop.cs                ← SetWindowPos, CreateWindowEx, HWND helpers
  DpiHelper.cs                   ← RasterizationScale / DPI utilities
assets/
  icon.ico
  icon.png
libmpv-2.dll                     ← Runtime dependency (must be next to .exe)
```

## libmpv P/Invoke Rules
- `libmpv-2.dll` is loaded via **P/Invoke** (`[DllImport("libmpv-2.dll")]`).
- **NEVER** use `mpv-sys`, bindgen, or any Rust/C native build steps.
- Graceful degradation: if `libmpv-2.dll` is missing at runtime, show an `InfoBar`
  with instructions instead of crashing.
- Functions wrapped: `mpv_create`, `mpv_initialize`, `mpv_command`, `mpv_set_option_string`,
  `mpv_set_property_string`, `mpv_get_property_string`, `mpv_free`,
  `mpv_terminate_destroy`, `mpv_wait_event`, `mpv_request_log_messages`.

## WinUI 3 Airspace Rule (CRITICAL)
The Win32 child HWND hosting libmpv video MUST NEVER overlap WinUI 3 XAML controls.
Layout must use a XAML Grid with dedicated rows/columns:
- **Row 0:** Custom TitleBar (MicaBackdrop, ExtendsContentIntoTitleBar=true)
- **Row 1:** `VideoViewport` (Border, fills remaining space) — Win32 child HWND is
  positioned exactly inside this area using `SetWindowPos` on `SizeChanged`.
- **Row 2:** `ControlBar` (native WinUI 3 controls: Play/Pause, Stop, Seek, Time, Volume, Speed)
- **Column 1 (optional):** Right SplitView Drawer (Playlist/Info)
Controls in Row 0 and Row 2 are pure XAML — always 100% visible and clickable.

## mpv Options (Mandatory)
```
hwdec=auto-safe
keep-open=yes
ytdl=yes
sub-auto=fuzzy
sub-codepage=auto
volume-max=200
```

## Verification Rule (Mandatory)
After ANY code edit, run:
```
dotnet build -c Debug -p:Platform=x64
```
Fix **all** errors and warnings before finishing the turn.
Never leave `TODO`, `NotImplementedException`, or placeholder stubs in production code paths.
Target: **0 errors, 0 warnings** as the definition of done.

## GitHub & Release Policy (Mandatory)
- **Public Repository:** `https://github.com/ItsOsitaro/SS-Player` (Account: `ItsOsitaro`)
- **NEVER push to GitHub or publish a release automatically** after code edits. Only commit/push and publish a release when the user **explicitly** asks to release/publish.
- **Versioning Rules (SemVer `X.Y.Z`):**
  - Standard release: increment patch by `+0.0.1` (e.g., `2.1.5` -> `2.1.6`).
  - Major/important release (only when the user explicitly calls it major/important/اساسی): increment minor by `+0.1.0` and reset patch to `0` (e.g., `2.1.5` -> `2.2.0`).
  - Update `MyAppVersion` in `installer.iss` to match the release version before running `package_release.ps1`.
- **Release Assets (Windows):** Upload both the Installer (`SS-Player-Setup-vX.Y.Z.exe`) and Portable ZIP (`SS-Player-Portable-vX.Y.Z-win-x64.zip`).
- **Privacy & User-Focused Docs:** Never commit secrets, logs, binaries, or internal `.agent/` folders. Write `README.md`, `README.fa.md`, and all GitHub Release notes strictly for **end users** (warm, attractive, clear, zero developer/programming jargon).
