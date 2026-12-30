# Scanline Studio 0.9.6-beta

**Draft for testing · Use Guided QSO in simulation only, with the radio disconnected.** Live transmit controls are available and can key a radio. Hardware testing is still pending.

Since [0.9.5-beta](https://github.com/Ar0xA/Scanline-Studio/releases/tag/v0.9.5-beta), you can practise a complete SSTV contact, give the received picture more room, and follow contest standings from your logger. The interface, offline Help and feedback forms now cover 11 languages.

## Practise a contact from CQ to 73

1. Open **Guided QSO** between Gallery and Logbook. Choose **Simulate QSO · Call CQ** or **Simulate QSO · Answer CQ**.
2. Follow the prompts to exchange pictures and signal reports with a simulated station. Try the other role to see both sides of the contact. Neither simulation transmits or adds a log entry.
3. Open **Set Guided QSO templates** to preview all five cards with sample callsigns and reports. Choose built-in cards or your own layouts. Pick one background per card or let Scanline choose from several photos.

## When the other station sends just a picture

The manual workflow can handle replies from another SSTV program without a special ID format. Ordinary FSK-ID identifies the sender. The picture carries the exchange.

- **Missing information.** RapidOCR and Tesseract read the picture locally. Matching callsigns and reports can fill in the fields for review. If the readings disagree or both readers miss a field, check the original and enter the details yourself.
- **Uncertain contact.** If the ID and picture leave it unclear who the reply is for, Scanline asks you to check. Choose **Ignore and keep waiting** for unrelated traffic or **Correct details** for a misread reply. If your partner stops responding, choose **End without logging** to leave an unfinished contact.
- **Your decision.** Confirm acknowledgements yourself. A picture-only reply requires manual review. OCR alone cannot authorize a transmission. The experimental extended FSK format remains limited to offline WAV tests.

## Receive, edit and log

- **Simple view** gives the picture more room on Receive. **Show all controls** brings back mode selection and image adjustments. The full view remains the default. Simple view leaves transmit controls active.
- **Audio and pictures.** Receive shows which input actually opened and whether audio is reaching it. WAV recording requires active reception. **File → Export received frame…** saves the picture shown when you opened the dialog, even if a new one starts arriving.
- **Transmit.** Manual SSTV and HamDRM sends require a prepared picture. Pinned templates show their recall keys. HamDRM guidance explains how image size and protection affect transmission time.
- **ADIF export.** Choose **Export all QSOs** for a full backup or **Export matches** for the current callsign and date filters. Check the exported count when the file is written.
- **Contest standings.** In **Logbook → Contest standings**, choose **Open logger CSV…**. Scanline reads the file every five seconds while the window is open. Your logger supplies the scores and QSOs in the last hour. Rankings cover only stations in that file. Scanline never writes to it. See the [sample CSV](https://github.com/Ar0xA/Scanline-Studio/blob/9c6f12ee03d565d539fb62a99d33d18f8b133949/samples/contest-standings.csv).

## Setup and languages

- Start with **Help → Station setup wizard** for audio, station details, radio control and identification. Replay any of 19 walkthroughs under **Options → General → Guided tours**.
- Brazilian Portuguese, French, Indonesian, Italian, Japanese, Polish, Russian, Simplified Chinese and Spanish join English and German. File dialogs now pick up language changes when they open.
- Scanline remembers window size and position by default and respects existing opt-outs. Native Wayland restores size and maximized state only.

## Before testing

- **Windows x64 test build.** Extract the whole ZIP into a new folder and run `ScanlineStudio.Host.exe`. Keep the DLLs, OCR models and language folders together. The .NET runtime is included. If Windows reports a missing `VCRUNTIME140` or `MSVCP140` DLL, install the [Microsoft Visual C++ x64 Redistributable](https://aka.ms/vs/17/release/vc_redist.x64.exe).
- **Templates.** Back up your templates before upgrading. Preview all five Guided cards after upgrading, especially if a custom template shares a starter card’s name. Punctuation around reports and acknowledgements can confuse the checks.
- **Files.** TIFF import remains disabled. Use PNG, JPEG or BMP. The bundled ImageSharp 3.1.12 library still has open advisories. For SSTV WAV replay, use 16-bit mono PCM.

## Live Guided TX limits

**Keep the radio disconnected for this trial.** A late CW-ID or an audio gap can cause Scanline to miss a callsign or associate it with the wrong picture. Live operation with other programs and physical radios still needs verification.

- **Manual TX** requires approval for each picture. Replies default to FSK-ID. CW-ID is also available for manual replies when enabled.
- **Automatic TX** is designed for one attended contact with ordinary FSK-ID, live reception, automatic mode detection and CAT with a working S-meter. Starting an automatic CQ or confirming a reply queues a real transmission without another prompt. Check the displayed station RSV before starting.
- **Channel checks** require five continuous quiet seconds. Decoded FSK activity or lost audio restarts the timer. Weak signals can go undetected. **Cancel automatic TX** cancels a queued send. **Stop TX** stops an active transmission.
- **If PTT release is unconfirmed, check the radio immediately.** Scanline blocks further sends, history replay, Tune and PTT tests. **Retry PTT OFF** requests release on the original connection without resending the picture. If the connection is gone, verify on the radio that transmission has stopped before restarting Scanline.

Use **Help → Report a bug…** or [open an issue](https://github.com/Ar0xA/Scanline-Studio/issues). Include your build number, operating system, language, SSTV mode and the steps that reproduce the problem.
