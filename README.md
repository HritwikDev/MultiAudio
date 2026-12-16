<p align="center">
  <img src="Assets/logo.png" width="96" alt="Multi-Output Audio Router logo"/>
</p>

<h1 align="center">Multi-Output Audio Router</h1>

<p align="center">
  Play the same audio to multiple output devices at once on Windows — speakers, headphones,
  and an HDMI display, all in sync, with independent volume per device.
</p>

<p align="center">
  <img alt="platform" src="https://img.shields.io/badge/platform-Windows%2010%2F11-0078D6">
  <img alt=".NET" src="https://img.shields.io/badge/.NET-8.0-512BD4">
  <img alt="license" src="https://img.shields.io/badge/license-MIT-green">
</p>

---

## Why

Windows only lets you set **one** default playback device at a time. If you want your audio
mirrored to more than one output simultaneously — say your desk speakers *and* a pair of
headphones, or your PC audio *and* a second monitor over HDMI — there's no built-in way to do
that. This app captures whatever's playing and fans it out live to as many devices as you pick.

## Features

- 🔊 Mirror system audio ("what you hear") to **any number** of output devices at once
- 🎚️ Independent volume slider and routing mode (stereo / mono / left / right) per output device
- 🛡️ The source device is excluded from the outputs automatically, preventing audio feedback loops
- ⚡ Low-latency WASAPI capture and render (no re-encoding, no virtual cable hacks)
- 🧩 Each output has its own buffer, so one flaky/slow device can't stall the others
- 🌗 Light and dark themes with a live header switch (follows Windows on first launch, then remembered)
- 🪟 Clean native WPF UI — pick a source, check the targets, hit start; smooth scrolling and animated controls

## How it works

```
WasapiLoopbackCapture (source device)
        │  ~10–20ms PCM chunks
        ▼
   fan-out in memory
   ┌────┬────┬─────────────┐
   ▼    ▼    ▼             ▼
 Device 1  Device 2  Device 3 ...
 (buffer → volume → WASAPI render)
```

See [`DESIGN.md`](DESIGN.md) for the full architecture write-up and design decisions.

## Requirements

- Windows 10 or 11
- [.NET 8 SDK](https://dotnet.microsoft.com/download) (to build/run from source)

## Getting started

```powershell
git clone https://github.com/HritwikDev/MultiAudio.git
cd MultiAudio
dotnet restore
dotnet run
```

### Build a standalone .exe

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```
The executable will be in `bin/Release/net8.0-windows/win-x64/publish/`.

## Usage

1. Launch the app — it lists your active playback devices.
2. **Choose your audio source** (defaults to your current default output device). That device
   is marked `SOURCE` in the output list and is skipped automatically, because mirroring a
   device back into itself would create an audio feedback loop.
3. **Pick your outputs** — tick every device that should play the audio, or use
   **Select all** / **Clear**.
4. **Start mirroring.** While running you can:
   - drag each output's volume slider (applies live),
   - change its routing mode (`Stereo`, `Mono`, `Left only`, `Right only`) live,
   - output selection and the source are locked so every ticked device is guaranteed to be
     mirrored.
5. **Stop** to release all devices.

If a source or output device disappears while mirroring, the app stops cleanly, restores the
controls and shows the error instead of pretending to still be running. Refreshing the device
list keeps your selections, volumes and routing modes.

### Appearance

- Use the **Dark** switch in the header to toggle between the light and dark themes. The first
  launch follows your Windows app theme; after that your choice is remembered
  (`%APPDATA%\MultiOutputAudio\theme.txt`). The title bar switches with the theme.
- Switching themes crossfades, and controls animate on hover, press, check and selection. The
  mouse wheel scrolls smoothly and the page fades in on launch.

## Project structure

```
.
├── MultiOutputAudio.csproj   # net8.0-windows, WPF, NAudio dependency
├── App.xaml / App.xaml.cs    # app entry point + merged resource dictionaries
├── Theme.xaml                # shared control styles and animations (theme-aware)
├── Themes/                   # LightTheme.xaml / DarkTheme.xaml colour palettes
├── ThemeManager.cs           # loads, saves and swaps the active palette
├── MainWindow.xaml(.cs)      # UI: source picker, output list, volume sliders, routing
├── AudioEngine.cs            # core: WASAPI loopback capture -> fan-out -> N WASAPI renders
├── DeviceItem.cs             # bindable view-model row for the device list
├── Assets/                   # app icon + logo
├── DESIGN.md                 # architecture & design decisions
└── LICENSE                   # MIT
```

## Known limitations

- Captures system-wide loopback, not a single app's audio.
- Device selection/volumes are kept across **Refresh devices**, not across app restarts yet.
- No sync-drift correction for very long (hours+) sessions.
- Stereo routing modes (`Mono`, `Left only`, `Right only`) require a stereo source;
  other channel layouts pass through unchanged.

## Roadmap

- [ ] Per-app audio capture (Windows process-loopback API)
- [ ] Save/restore last device selection + volumes
- [ ] System tray mode + hotkeys to toggle a device on/off
- [ ] MSIX installer

## Contributing

Issues and PRs are welcome. For anything non-trivial, please open an issue first to discuss
what you'd like to change.

## License

[MIT](LICENSE)
