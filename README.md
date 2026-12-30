# Scanline Studio

Website: [scanlinestudio.app](https://scanlinestudio.app)

A ground-up rewrite of [YONIQ](https://github.com/w0eeemst/YONIQ) (a fork of MMSSTV) into a modern,
cross-platform amateur radio SSTV application — .NET 8 + Avalonia UI, targeting Windows, Linux, and macOS.

## Status

**Core loop working end-to-end**: receive an SSTV picture over a real audio device, send one (with
crop/rotate/overlay-text editing before transmit), and control a radio via Hamlib, rigctld, flrig, or
OmniRig (Windows-only) for frequency and PTT. Also built: RX history + logbook (SQLite, ADIF export,
ADIF UDP forwarding to GridTracker2/N1MM/Log4OM), QRZ lookup, a waterfall/spectrum display, and an
Options dialog covering audio devices, CAT backends, and station identification (CW-ID/FSK, NR/RST).

Start **Help → Station setup wizard** to configure audio, station details, optional CAT and identification.
The **Receive** walkthrough appears once after the welcome notice, or at startup if the notice is hidden.
Choose **Help → Tour this tab** on any of the five main tabs for a walkthrough with arrows.
In **Options → General → Guided tours**, choose any of 19 tours to run now or on your next visit.
Audio, Radio / CAT and the Tone Generator also offer **Take a tour**. Choose **Help → Template editor tour**
to walk through the editing controls on Transmit.

## Guided SSTV contacts

**[0.9.6-beta testing status](RELEASE_NOTES.md) · Use simulation with the radio disconnected for now.**
Live TX remains available in the interface. Late CW-ID evidence and hardware testing are still
[open](BACKLOG.md#guided-qso-and-096-beta).

Open **Guided QSO** between Gallery and Logbook. Select **Take a tour** or open any **[?]**
for help. Try **Simulate QSO · Call CQ** or **Simulate QSO · Answer CQ** to exchange sample
pictures with Scanline without transmitting or logging. **Set Guided QSO templates** checks all
five cards before saving.

Manual operation requires a review for each send. **Automatic TX** uses ordinary FSK-ID and
your station RSV for one attended contact. You enter incoming reports from the pictures.
Starting automatic CQ or confirming a reply queues a real transmission without further approval.
The five-second quiet check can miss weak signals. **Cancel automatic TX** cancels the queue
and **Stop TX** stops a transmission. If PTT release is unconfirmed, check the radio immediately.
**Retry PTT OFF** requests release without resending the picture.

- [Operator guide](assets/help/index.html#guided-qso) and [interactive design walkthrough](sstv-qso-walkthrough.html)
- [Experimental FSK v2 packet format and test vectors](assets/help/index.html#guided-fsk)
- [Offline reference tool](tools/ScanlineStudio.GuidedFsk/README.md) and [compatibility results](sstv-qso-assistant.md#reproduce-the-compatibility-checks)

The experimental FSK message is confined to WAV files. It leaves the entire ordinary picture,
callsign, optional NR and closing guard intact. Full receiver interoperability is still being tested.

## Language and Help

Choose the interface language in **Options → General**. **Help → User guide** opens the
matching offline guide, with English as the fallback. See the [language list](assets/locale/locales.json)
and [translation instructions](assets/help/README.md#adding-a-translated-guide).

## Start here

- [BACKLOG.md](BACKLOG.md) — the current work list: what's in progress, what's next.
- [build_linux.md](build_linux.md), [build_osx.md](build_osx.md), [build_windows.md](build_windows.md)
  — per-OS build prerequisites and troubleshooting.
- The offline in-app user guide lives in `assets/help/`, reachable from Help > User guide inside the
  running app.
- [LICENSES.md](LICENSES.md) — why this project is GPL-3.0-or-later, and what legacy assets were
  deliberately excluded from the port.
- [scanlinestudio.app](https://scanlinestudio.app) — end-user docs and downloads.

## Building

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) (Avalonia 12 needs it to build; the app still targets `net8.0`, so also install the [.NET 8 runtime](https://dotnet.microsoft.com/download/dotnet/8.0) to run the tests), plus a native C
toolchain for the audio backend's shim (`gcc`/`clang`/MSVC depending on OS — see the per-OS guide
below for exact prerequisites and troubleshooting):

- [build_linux.md](build_linux.md)
- [build_osx.md](build_osx.md)
- [build_windows.md](build_windows.md)

Once the toolchain is in place, the build itself is the same three commands on every OS:

```bash
dotnet build ScanlineStudio.sln
dotnet test ScanlineStudio.sln
dotnet run --project src/ScanlineStudio.Host
```

## Legacy source

The original C++Builder/VCL codebase this project is modernizing lives upstream at
[w0eeemst/YONIQ](https://github.com/w0eeemst/YONIQ). It is not vendored into this repository.

## License

GPL-3.0-or-later. See [COPYING](COPYING) and [LICENSES.md](LICENSES.md) for the full reasoning.
[COPYING.LESSER](COPYING.LESSER) is kept because the ported YONIQ/MMSSTV code was received under
LGPL-3.0-or-later.

## Experimental NDS-500 WAV conversion

This branch supports one complete picture per recording using [SSTV Next 1.2-test2](https://github.com/hg0mv/SSTV-Next/releases/tag/nds500-1.2-test2) draft 0.2.
Install its trusted `nds_enc` and `nds_dec` tools separately. On Linux, run `make nds_enc nds_dec` in the tagged upstream source.
Pass the absolute directory containing those binaries. The tools run with your account's permissions.

```sh
dotnet run --project src/ScanlineStudio.Host -c Release -- --nds500 /absolute/path/to/tools encode R TEST input.png radio.wav
dotnet run --project src/ScanlineStudio.Host -c Release -- --nds500 /absolute/path/to/tools decode radio.wav received.png
```

Choose XR, R or F and supply a callsign of up to 12 ASCII letters, digits or slashes.
Scanline Studio fits the picture into 320×256 without stretching, targets a 3,000-byte JPEG 2000 image
and asks the reference modem for a 48 kHz WAV. The receiver accepts JPEG 2000, JPEG or PNG and writes a new PNG.
Exit codes are 0 for success, 2 for no completed transfer and 1 for an error or cancellation.
Existing outputs are preserved. The command exits before starting the desktop, radio or audio devices.
There is no live reception, transmission, progressive preview or repair request in this prototype.

For integration tests set `SCANLINE_NDS_TOOLS` to the same absolute directory and run
`dotnet test tests/ScanlineStudio.Host.Tests -c Release --filter FullyQualifiedName~Nds500`.
