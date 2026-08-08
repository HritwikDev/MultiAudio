<p align="center">
  <img src="MultiOutputAudio/Assets/logo.png" width="96" alt="Multi-Output Audio Router logo"/>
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
- 🎚️ Independent volume slider per output device
- ⚡ Low-latency WASAPI capture and render (no re-encoding, no virtual cable hacks)
- 🧩 Each output has its own buffer, so one flaky/slow device can't stall the others
- 🪟 Simple native WPF UI — pick a source, check the targets, hit start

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
git clone https://github.com/<your-username>/multi-output-audio-router.git
cd multi-output-audio-router
dotnet restore
dotnet run
```

### Build a standalone .exe

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true
```
The executable will be in `bin/Release/net8.0-windows/win-x64/publish/`.

## Usage

1. Launch the app — it lists your active playback devices.
2. Pick a **Source** (defaults to your current default output).
3. Check the boxes next to the **target devices** you want the audio mirrored to.
4. Click **Start Mirroring**. Adjust each device's volume live with its slider.
5. Click **Stop** to release all devices.

## Project structure

```
MultiOutputAudio/
├── MultiOutputAudio.csproj   # net8.0-windows, WPF, NAudio dependency
├── App.xaml / App.xaml.cs    # app entry point
├── MainWindow.xaml(.cs)      # UI: source picker, target checklist, volume sliders
├── AudioEngine.cs            # core: WASAPI loopback capture -> fan-out -> N WASAPI renders
├── DeviceItem.cs             # bindable view-model row for the device list
└── Assets/                   # app icon + logo
DESIGN.md                     # architecture & design decisions
```

## Known limitations

- Captures system-wide loopback, not a single app's audio (per-app capture is on the roadmap)
- No persistence of last-used device selection yet
- Not intended for hours-long sessions requiring sample-accurate sync between outputs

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
