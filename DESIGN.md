# Multi-Output Audio Router — Design Doc (v1)

## Problem
Windows only lets one device be the default playback device at a time. There's no
built-in way to send the same audio to, say, speakers + headphones + an HDMI display
simultaneously.

## Goal
Mirror a chosen audio source (system "what you hear") to N output devices at once,
in near-real-time, with independent per-device volume, through a simple desktop UI.

## Non-goals (v1)
- Per-application audio capture (only system-wide loopback)
- Cross-platform support (Windows-only, WASAPI-based)
- Long-session drift correction between outputs (fine for music/media; not a pro
  audio sync tool)

## Tech stack
| Layer   | Choice                  | Why |
|---------|--------------------------|-----|
| Language| C# / .NET 8              | First-class WASAPI interop, fast to ship a desktop app |
| UI      | WPF                      | Native Windows look, simple data binding for a device checklist |
| Audio   | NAudio (WasapiLoopbackCapture + WasapiOut) | Wraps WASAPI COM interop; shared-mode render auto-resamples, so mismatched device sample rates aren't our problem to solve by hand |

Raw C++/WASAPI would shave a few ms of latency but costs far more dev time for a
v1 — NAudio is the right tradeoff here.

## Architecture
```
WasapiLoopbackCapture (source device)
        │  ~10–20ms PCM chunks, on DataAvailable
        ▼
   fan-out in memory
   ┌────┬────┬─────────────┐
   ▼    ▼    ▼             ▼
 Ch.1  Ch.2  Ch.3   ...   Ch.N
 (BufferedWaveProvider → VolumeSampleProvider → WasapiOut → real device)
```
Each output channel owns its own ~500ms jitter buffer and render thread. If one
device stalls (e.g. Bluetooth hiccup), it drops its own old samples
(`DiscardOnBufferOverflow`) instead of blocking capture or the other channels.

## Key risks / decisions
- **Mismatched device formats** — handled by WASAPI shared-mode resampling; no
  custom resampler needed for v1.
- **Sync drift over long sessions** — acceptable for v1's use case (media
  playback); could add periodic buffer-fill monitoring later if needed.
- **System-wide vs per-app capture** — v1 taps a device's loopback (everything
  playing through it). Per-app capture needs Windows' newer process-loopback
  API and is a v2 item.

## MVP feature list
1. Enumerate active render devices
2. Pick a source device (defaults to system default output)
3. Checkbox-select target devices
4. Start / Stop mirroring
5. Per-device volume slider
6. (v1.1) Persist last-used selection between launches

## Milestones
1. `AudioEngine` core — capture + fan-out + render (this is the risky/novel part)
2. WPF shell wired to the engine
3. Per-device volume + polish
4. Installer / packaging (`dotnet publish` self-contained, later MSIX)
