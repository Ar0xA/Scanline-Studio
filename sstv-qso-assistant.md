# A guided SSTV QSO in Scanline Studio

Implementation plan · 29 December 2026 · original base `0.9.5-beta` at `007a09b5`

**Current candidate · 0.9.6-beta at `bb17d2d0`.** Use simulation with the radio disconnected while testing is pending. The app includes the five cards, both simulations, manual sends, attended automatic TX with ordinary FSK-ID, and a log draft. The extended FSK v2 packet remains confined to offline WAV tests. The [release notes](RELEASE_NOTES.md) describe what is available. The [backlog](BACKLOG.md#guided-qso-and-096-beta) tracks the unresolved CW window, layout validation, upgraded libraries and Help.

**Give the operator one next picture to review.** Start with **Call CQ** or **Answer CQ**. Scanline chooses the template, fills it, keeps the contact together across pictures and prepares the next reply. In manual mode the operator checks the picture, listens for the end of the other station's transmission and presses **Send** each time. Either station can use ordinary SSTV throughout.

[Open the interactive walkthrough](sstv-qso-walkthrough.html) locally to try the five pictures, change a report and compare an ordinary reception with matching or conflicting IDs. This early concept alternates between stations. In the app, open **Guided QSO** before Logbook and simulate a QSO from one station throughout. The simulation uses sample pictures and never transmits or logs.

## Learning the controls

On the first visit without saved Guided QSO settings, a five-step tour highlights the two simulation buttons, templates, calling CQ, answering and automatic TX. **Skip tour** and **Finish tour** remember the choice independently of the card setup. **Take a tour** replays it from the start screen. The **[?]** buttons support hover, click and keyboard activation. A tour cannot start a real or simulated contact.

### Station setup wizard

Choose **Help → Station setup wizard** or the wizard button in the first Receive step or Options → General. Move between Audio, Station, Radio / CAT and Identification with Back and Next. These are the editable Options pages. **Exit setup** leaves edits in the open dialog. **Save** commits settings and closes it. Connect saves changes immediately, and TX audio sliders apply directly. Test PTT and Tune can key the radio. The wizard never runs those commands for you.

### Tours on the main tabs and in setup

Choose **Help → Tour this tab**. Each popup points to the actual controls. Use **Next**, **Back** or **Esc**. To restart any tour, choose **Options → General → Guided tours**, pick a tour and select **Save and run tour**. This saves the other changes in Options too. To see the tour later, tick **Show the tour next time I open this screen** and save. Skip or finish clears that tour’s reminder.

| Screen | What the arrows show |
| --- | --- |
| Receive | Listening, incoming picture, sender’s callsign and preparing a reply |
| Transmit | SSTV mode, reply layout, preview and the transmit button |
| Gallery | Search, picture details, using a picture for a reply and adding an inset |
| Guided QSO | Simulations, templates, calling, answering and automatic TX |
| Logbook | Search, contact draft, sent and received reports and saving |
| Audio | Capture device, playback device, sample rate and stereo channel |
| Radio / CAT | Backend, connection tests, TX audio level and SWR cutoff |
| Calibration → Tone generator | Frequency, duration, current level and Tune |
| Template editor | New layout, text, inspector, QSO fields and saving |
| Station | Callsign, locator and default report |
| Identification | CW and FSK transmission, decoding and optional fixed NR/RST text |
| Decoder | Squelch, filters, buffering and slant |
| Spectrum and waterfall | Views, frequency span, contrast and peak hold |
| Favourites | Add, frequency, mode, filter and save |
| Macros | Tokens, custom fields and sample text |
| QRZ.com and forwarding | Lookup, testing and separate UDP destinations |
| WAV | Recording, decoding and reviewing a picture |
| HamDRM | Receive setting, transmit profiles and VOX tone |
| Storage | Image and audio folders, profiles and database backups |

Choose **Take a tour** on the Audio or Radio / CAT page in Options or in the Tone Generator dialog. **Help → Template editor tour** opens Transmit. If both Transmit and Template Editor reminders are enabled, complete or skip the Transmit overview first. The editor tour starts the next time you open Transmit.

The radio header stays accessible on the main tabs. Receive opens once after the welcome notice, or at startup if the notice is hidden. Its reminder clears when the walkthrough appears, even if you switch tabs. Guided QSO has its own first-use reminder. Automatic tours wait for a later visit if an image is being decoded, the radio is tuning or transmitting, or automatic TX is armed. The preferences are stored per tour in `TabTours`. An existing `GuidedQsoTourSeen` preference is respected until a new choice is saved.

## Template setup and automatic TX

**Set Guided QSO templates** is the first action. Save renders all five turns with representative data through the same field checks as a live send. A failure identifies the slot, shows a valid example and leaves the previous profile intact. A live render checks the actual calls and reports again. The operator checks legibility.

Each slot can keep its own template background, use a single local photo or choose randomly from multiple selected files. Scanline saves the paths with the slot and verifies every file before saving. A new card picks once, crops the photo to cover the canvas and keeps the same image through report edits, review and TX. Clearing the selection restores the original template. If a selected photo is missing, fix the selection before sending.

**Automatic TX · FSK-ID…** applies to one attended contact. It displays the station RSV before arming and uses ordinary FSK-ID for both roles. Existing station settings, NR text and the on-air format stay unchanged. Start CQ or confirm a completed live picture from the expected FSK sender on the current channel. Read any incoming report and acknowledgement from the picture. That action queues one send without another approval. An ID event alone cannot queue a turn.

[GuidedChannelWatch](src/ScanlineStudio.Application/GuidedChannelWatch.cs) requires five continuous seconds of fresh live audio, an idle decoder and CAT readings between −60 and −42 dB relative to S9, with gaps of at most one second. This heuristic can miss weak stations. The banner distinguishes activity from missing data. Stop TX, cancellation and leaving the tab disarm the queue. A permit belongs to one turn and is checked before pausing RX and immediately before the transmit slot. There is no unattended repeat. The queue expires in two minutes and the contact authorization in 30 minutes. For operational steps see the [operator guide](assets/help/index.html#guided-qso).

### Current transmit safeguards

- Standalone FSK-ID, including NR-only activity, and capture loss restart the quiet interval. The automatic permit is rechecked through RX pause and CAT dispatch. A quiet reading cannot rule out weak signals.
- A queued manual Guided request on a CAT-controlled radio must still match the approved connection, frequency, mode and control revision at dispatch. Timeout or cancellation revokes a queued request. Software cannot retract a command already sent to hardware.
- If Guided PTT release is unconfirmed, check the radio immediately. Resetting the exchange or switching radios leaves the warning active. Sends, history replay, Tune and PTT tests stay blocked. **Retry PTT OFF** sends only OFF and requires the original connection to confirm it. If that connection is gone, verify transmission has stopped on the radio before restarting Scanline.

The [follow-up audit](publish/reaudit-88d973b/review.md) predates these fixes. A pending CW result can still be lost when reception pauses or assigned across an input gap. CW alone cannot authorize an automatic reply.

## Manual contact workflow for later testing

1. Open **Guided QSO** before **Logbook**. In **Set Guided QSO templates**, preview each of the five cards and save your choices. The responder starts with **FSK-ID**. **CW-ID** and **Both** are available when enabled in station settings. The caller uses the station settings.
2. Try **Simulate QSO · Answer CQ** first. For live use, set your callsign in Options and choose **Call CQ manually** or **Answer CQ manually**. A responder takes the mode from the accepted CQ.
3. Pick a completed live picture, press **Open picture**, check the sender and confirm the picture is a CQ or addressed to you. Only recent saved live receptions are eligible. Use manual Transmit if the picture was never saved or the ID uses a sound file.
4. Check the report they gave you against the picture. **Use CW report** appears for a complete matching directed message when CW reception is enabled. Confirm acknowledgements yourself. Leave the echo blank unless they repeated your report.
5. Enter the RSV you give them. The optional station default fills this field once and stays editable. Sync SNR is shown separately. **Change picture** clears your pending reply and lets you reopen or replace the received picture before sending. A missing or unsuitable layout can be replaced for this turn with **Use built-in card**.
6. Press **Review transmission**, check the picture, duration and IDs, then listen before pressing **Transmit**. Each manual send requires a fresh review. If PTT release is uncertain, follow the recovery instructions above and do not resend the picture. The last 73 is optional. **Review log entry** opens a draft for you to check and save.

**Current limits.** The pictures carry the full exchange. Live sends retain ordinary station identification. No extra FSK packet or automatic CW exchange text is transmitted. The CW suggestion uses the existing decoder. It can miss long messages at the default listening duration. Measurement-based RSV scoring still needs graded receptions. The remaining sections include design targets and lab proposals, including controls that are not yet available.

## 1. What the operator sees

The [WSJT-X guide](https://wsjt.sourceforge.io/wsjtx-main_en.html) shows the useful interaction pattern of choosing a contact, generating the next message and reviewing the exchange before logging. SSTV pictures vary in duration, anyone can transmit on the same frequency and a callsign alone says nothing about the intended recipient. Use completed pictures and explicit choices as the clock. There are no time slots or automatic retries.

[VE6TL's SSTV walkthrough, pages 23–24](https://sastar.ve6hams.ca/files/SSTVINTRO.pdf#page=23) illustrates the CQ, report, reply with optional picture inset and optional final 73. [QSSTV's transmit guide](https://www.qsl.net/o/on4qz/qsstv/manual/_t_x_s_s_t_v.html) also uses an RSV field and a received-picture element. Keep that familiar vocabulary.

### One exchange from both stations

A is PA1ABC. B is DL2XYZ. The reports deliberately differ. Each station reports **the picture it received**. R means “I received your report”. The final courtesy picture is offered by default and can be skipped.

| Turn | Picture on air | What the receiving operator sees next |
|---|---|---|
| 1 · A calls | **CQ SSTV DE PA1ABC** | B chooses **Answer PA1ABC**. The report card opens with A's call, B's identity and a suggested report. |
| 2 · B reports | **PA1ABC DE DL2XYZ · UR RSV 574** | A chooses DL2XYZ from the replies. **They gave me 574** and **I give them 585** appear separately. |
| 3 · A confirms and reports | **DL2XYZ DE PA1ABC · R 574 · UR RSV 585** | B checks that A acknowledged 574. Scanline prepares **Confirm & 73** with 585. |
| 4 · B closes | **PA1ABC DE DL2XYZ · R 585 · TNX 73** | A can **Send final 73** or **Finish & review log**. B can review the log immediately. |
| 5 · A closes | **DL2XYZ DE PA1ABC · 73** | B sees **Final 73 received** on the same contact if still open. Neither side prepares another reply. |

A's log is sent 585, received 574. B's is sent 574, received 585. No report is invented if one is unreadable. Offer **Ask for repeat** via the ordinary editor, or **Keep listening**. A repeat never counts as the next turn.

### Give Guided QSO its own tab

Add **Guided QSO** before **Logbook** in the [fixed window](src/ScanlineStudio.UI/Views/MainWindow.axaml). Keep the Logbook shortcut and draft routing tied to its new index. The operator stays at one station for the entire contact. Keep simulated and live actions visually distinct.

- **Guided QSO** — choose **Call CQ**, **Answer a CQ** or **Set Guided QSO templates**. Compare the last received picture on the left with the next outgoing picture on the right. Show the contact, step, reports and one primary action. While waiting, keep the last sent picture labelled as such. Show mode, duration including IDs, keying method and global Stop TX before a live send. The operator approves each transmission.
- **Receive** — offer **Answer CQ** for a selected live picture. For replies to our CQ, list recent candidates in Guided QSO with time, call, source and thumbnail. The operator chooses the station. New frames never steal focus or change tabs.
- **Transmit** — create and edit layouts in the existing editor. The guided preview loads its own copy and leaves manual work alone.
- **Gallery** — preserve **Use for reply** as an explicit inset override. A historical picture can supply artwork or start an ordinary manual reply. It cannot satisfy a live turn.
- **Logbook** — **Review log** opens one editable draft. Keep the existing dirty-draft prompt, explicit Save and single picture link. Offer the primary received frame by default and let the operator change it. Never overwrite manual corrections, save twice on a late 73 or auto-forward a draft.

Example at A after choosing B, with enhanced data available

```text
GUIDED QSO   ·   3 of 5   Confirm + report             [End QSO]
PA1ABC working DL2XYZ                         14:06 UTC
Last received picture         Your next picture
┌──────────────────────────┐  ┌─────────────────────────────┐
│ PA1ABC DE DL2XYZ         │  │ DL2XYZ DE PA1ABC            │
│ UR RSV 574               │  │ R 574        UR RSV 585     │
└──────────────────────────┘  └─────────────────────────────┘
Received 574 · FSK-ID         I give them [585] · Suggested
Martin M1   ·   Duration incl. IDs   ·   CAT    [Send to DL2XYZ]
```

**Ordinary ID only** shows “DL2XYZ sent this picture. Is it for PA1ABC?” with **For me**, **Another station** and a blank received report. While an ID is pending the operator can already read the picture and type a call. A matching enhanced frame can fill and prepare in the background. A disagreement shows the two readings alongside the picture and requires **Use picture / correct fields**. Never silently replace a typed value.

Use compact rows, text alongside colour, keyboard focus in reading order and no default Enter-to-transmit. Collapse details before shrinking the pictures. Check both locales at 1280 × 720, normal and Large. Keep station-wide identification switches in Options → Identification. The reply preference belongs to Guided QSO.

### Choose how to answer

In **Set Guided QSO templates**, show **Reply ID** with three choices. Start on **FSK-ID** for a new responder profile. Remember the choice for both responder pictures, the report and the closing 73. Show it beside the outgoing preview so the operator can change it for this contact. Receiving CW or both IDs never changes that preference. The caller’s own CQ settings remain independent.

| Reply ID | What the responder sends | When to choose it |
|---|---|---|
| **FSK-ID** (default) | Ordinary FSK callsign and any configured NR. With a compatible peer, the separate FSK message can also carry the step, calls, token and reports. | Routine replies. The checked packet and explicit fields make it the first choice to test. No Morse tail is needed. |
| **CW-ID** | Morse identification. The optional structured version gives the step and report in readable Morse. | CW preference or a station without FSK. Associate the exchange manually because CW lacks the token. |
| **Both** | The same reply over both selected channels, with one picture and one PTT cycle. | Deliberate redundancy when the additional airtime is acceptable. |

Show the effective outgoing ID, whether extra exchange data will be sent, and total duration before Send. If the chosen ID is disabled or conflicts with custom CW or a sound file, offer **Review identification settings** or **Use current station settings**. Never silently enable a transmitter option, substitute another ID or overwrite saved settings. The choice is a responder preference. The decoder comparison below measures CW only, so relative FSK reliability still needs field testing.

### Set up once

Show five thumbnail rows in **Set Guided QSO templates** in on-air order. Each has a role, saved template, **Choose**, **Edit a copy** and a preview with sample data. Show which rows I send as caller (1, 3, 5) or responder (2, 4). Allow one saved layout for multiple rows. Include a switch to offer the last 73 and a report preference. A dry run previews both sides without keying.

| Slot | Required visible information | Initial layout |
|---|---|---|
| CQ | CQ and my call | Existing CQ |
| Report | Both calls and my report | Existing reply, optional reply picture |
| Confirm + report | Both calls, acknowledgement and my report | Copy of reply with an acknowledgement line |
| Confirm + 73 | Both calls, acknowledgement and 73 | Copy of 73 with an acknowledgement line |
| Final 73 | Both calls and 73 | Existing 73 banner |

Reuse `%m` for my call, `{his_call}`, `{his_grid}`, `{rsv}` for the report I give and the existing contact-bound picture. Propose **one** new fill field `{rsv_received}` for the confirmed report they gave me. Use an explicit R on acknowledgement layouts. Provide a plain R variant when a report was acknowledged without numeric echo. Never print an unconfirmed number. Generate fresh sample artwork only from built-in text/shapes and operator-selected images.

Bind slot choices to [template IDs](src/ScanlineStudio.Application/ITemplateStore.cs), independent of translated names or rack positions. Store mappings and preferences separately from template files. Show **Choose replacement** on deletion or reimport with a new ID. Preserve user edits, undo, background and normal template export. Check field presence and resolved values, warn about clipping, and show actual rendered output for visual checks. One-off edits belong to this card. If the editor has unsaved work, prompt before replacing it. Never load a template into it on an RX callback.

## 2. How to suggest an honest report

Use the [IARU Region 1 RSV scale, page 36](https://www.iaru-r1.org/wp-content/uploads/2019/10/1-Eth-operating-EN-iaru-PRINT-1july2008.pdf#page=36). Keep a three-digit editable field with a short picker for each digit. Show the basis of each suggestion on demand.

| Digit | What can fill it | When uncertain |
|---|---|---|
| R · readability 1–5 | Operator judges whether calls and text can be read. | Use the configured starting value marked **Default**, or leave blank. |
| S · strength 1–9 | When available, summarize fresh [rig readings relative to S9](src/ScanlineStudio.Abstractions/Radio/RadioState.cs) during this picture only. Validate calibration and conversion per backend before suggesting a digit. | No rig, stale samples or unsupported meter means default or manual. Zero dB relative to S9 means S9. |
| V · video 1–5 | Show the picture and its [stored sync-pulse SNR](src/ScanlineStudio.Abstractions/Imaging/IReceiveHistoryStore.cs). Later suggest V from a validated mapping of reception evidence to operator ratings. | No valid measurement, AVT, or poor confidence means default or manual. A completed frame can still be unreadable. |

Start with the configured `DefaultRst` (normally 595), respecting an intentionally blank setting. Label it **Default**. Never infer the received report from it. Let users choose **Suggest from measurements** once calibrated. Keep corrections sticky for that turn. Display a measured dB value separately from RSV. Scanline measures sync tone against noise in 400–2500 Hz, which cannot directly determine text readability, S units, image quality or an FT8 report.

The older telemetry survey predates [the shipped estimator](src/ScanlineStudio.Abstractions/Sstv/ISstvDecoder.cs). [SNR-HFNOISE](BACKLOG.md) still lacks real HF validation. Collect permissioned captures including fading, slant, interference, clean sync with damaged text and multiple modes. Have operators independently grade original received pictures. Test on held-out stations and modes against the default-only baseline. Report errors per digit, especially falsely high ratings, coverage and overrides. Ship a suggestion only where it improves on the baseline. Do not assign arbitrary dB cutoffs.

## 3. Carry the exchange in both IDs

**Keep the ordinary FSK callsign and CW identification usable on their own.** Exchange data is optional redundancy. The on-air picture always carries the complete human exchange.

### Why the existing NR field fails

The [MMSSTV FSKID description](https://www.slowscantv.com/information/mmsstv/fskid.php) defines a callsign followed by an optional contest number. Checked the local MMSSTV and YONIQ FSKID notes and both YONIQ code paths with CP932 decoding.

- TX `Main.cpp` 6904–6965 filters the exchange and skips its first three characters. RX `sstv.cpp` 2465–2551 accepts up to 16 call characters and eight text NR characters or a compact number. `Main.cpp` 3628–3651 protects the current contact and prepends **595** to the decoded suffix.
- In an offline [Scanline encoder](src/ScanlineStudio.Core.Sstv/FskStationIdEncoder.cs) probe, setting NR/RST to `574` produced identical audio to callsign alone. `574123` sends the suffix 123, displayed as **595123**. Hiding 574 in `595574` would create a spurious contest exchange. Preserve the existing static NR setting and keep this legacy display out of the assistant's received RSV.
- The local QSSTV reference `src/sstv/visfskid.cpp` 165–198 (UTF-8) emits a call at the checksum and clears a string longer than nine characters. Appending data to a call risks losing even the sender. Test long and portable calls against the same receiver's ordinary baseline. Include `W1G`, whose checksum is also the end marker `0x01`. This QSSTV source checks for the marker before processing a checksum. The effect on an actual receiver needs testing.
- YONIQ `Main.cpp` 7016–7026 orders FSK before CW or sound-file ID. Its `sstv.cpp` 2942–2949 sends the least significant bit first, despite the order pictured in `fskid.txt`. Follow actual code and captured audio.

### Current experiment · FSK v2

The [implementer guide](assets/help/index.html#guided-fsk) and [German guide](assets/help/de/index.html#guided-fsk) specify the packet, waveform, rejection rules and five hex vectors. The format is experimental and file-only. It has no assigned identifier. The [packet codec](src/ScanlineStudio.Application/GuidedFskPacket.cs) carries the five turns below. The [modem](src/ScanlineStudio.Core.Sstv/GuidedFskModem.cs) is independent of ordinary FSK-ID. Neither is called by the live audio paths. The structured CW strings in the table are a separate proposal.

Leave the complete image, FSK callsign, optional NR and final guard intact. Append 200 ms silence, Manchester-coded v2 at 1500/1700 Hz and 10 ms per tone, then 200 ms silence. The ordinary 1900/2100 Hz receiver can still be looking for a start after its closing guard, so avoid an immediate new burst. Use pilot `0x977` and version 2. A two-call 150-bit message takes 3.40 s including gaps. No CW or sound file in this profile. Do not mix it with the retired v1 experiment.

The reference receiver scans a maximum of 30 seconds in eight timing phases, trying both pair alignments. It compares Goertzel power for both tones in each chip. It rejects weak or ambiguous symbols, equal tone pairs, bad fields, bad CRCs and multiple bursts. Timing hypotheses within one chip of the same packet count once. The receiver can decode a tail without silence. A decoded packet is an observation. `Offer` also requires the ordinary sender on the same picture and checks the expected exchange state. The UI never transmits based on decoded data alone.

### Reproduce the compatibility checks

Run the [reference utility](tools/ScanlineStudio.GuidedFsk/Program.cs) from the checkout with the .NET 10 SDK, .NET 8 runtime and Python 3. The sample command creates a new subdirectory and runs both stations through one example contact. It checks final Robot 36 rows, a single expected FSK call per picture, unchanged PCM prefixes, separately saved tails, packet readback and exchange state. The independent Python implementation uses polynomial long division and precomputed tone tables. Use an unused directory for its output.

```sh
dotnet run --project tools/ScanlineStudio.GuidedFsk -- samples ./lab
python3 scripts/guided_fsk_vectors.py --wav ./vectors
dotnet run --project tools/ScanlineStudio.GuidedFsk -- read ./vectors/2-tail.wav
```

| Check | Evidence | Limits |
|---|---|---|
| Current Scanline | The five Robot 36 standard and combined pairs all passed the sample command. Five independently generated 48 kHz tails decoded exactly. | Controlled examples. The tool has no audio device or rig connection. |
| Current Scanline MN73 | The ordinary sender ID and absent, compact 123 or text ABC NR matched. No extra starts or restarts. Relative next picture anchor within one sample. | Synthetic 11,025 Hz probes in [GuidedFskAudioTests](tests/ScanlineStudio.Application.Tests/GuidedFskAudioTests.cs). |
| Scanline tags v0.9.3-beta (f972952a) and v0.9.5-beta (24e6becd) | Each decoded all five consecutive Robot 36 frames and identical ordinary calls in order, without restarts. All pixels matched the equal-duration silence control. | Core decoders built from tags. Input chunks of 935 and 1024 samples respectively. The zero-gap control differed on frames 2 and 4, with mean absolute RGB channel deltas 0.761 and 0.788 on a 0–255 scale. Equal silence reproduced those differences. |
| YONIQ component | The original `CSSTVDEM::DecodeFSK` (CP932 `sstv.cpp` 2378–2606) returned the same five calls and no extra NR or narrow mode events for both sequences with filter offsets 0 and ±25 Hz. | Standalone C++ harness using Scanline LevelAgc and SyncEnvelopeDetector, stubbed string helpers and mode notifications. No test of the Windows executable, front end or UI. |
| QSSTV 9.5.11 component | The original FSK state machine (UTF-8 `src/sstv/visfskid.cpp` 36–344) returned the same five calls for both sequences at 0 and ±25 Hz. | Standalone C++ with Qt signals and strings substituted. Frequency input from SciPy polyphase resampling to 12 kHz then Hilbert phase differences, zero below amplitude 500 in signed 16-bit units. No test of QSSTV's own demodulator or UI. |

Keep v2 out of live TX until independent full-receiver checks pass. Import the paired files in MMSSTV, YONIQ and QSSTV. Record version, picture, ordinary ID, NR, duplicate events and following-frame acquisition. Check additional modes, longer calls, actual radio noise and imperfect timing. Do not enable a CW combination based on FSK-only tests.

### Exchange semantics and future CW trials

Use a single immutable message to render the card and the selected ID tails. A starts a fresh exchange token on CQ. Enhanced FSK answers echo that token. CW-only replies require manual association. A selects one caller, then both calls and the token must match. A deliberate repeat reuses the turn and token. A new CQ starts afresh. Acknowledgement means the previous report was received. FSK can also echo its exact value.

| Step | FSK from → to | New RSV | Acknowledged RSV | Human-readable CW candidate |
|---|---|---|---|---|
| CQ | PA1ABC → all | — | — | `DE PA1ABC CQ K` |
| REPORT | DL2XYZ → PA1ABC | 574 | — | `DE DL2XYZ PA1ABC UR 574 K` |
| CONFIRM + REPORT | PA1ABC → DL2XYZ | 585 | 574 | `DE PA1ABC DL2XYZ R 585 K` |
| CONFIRM + 73 | DL2XYZ → PA1ABC | — | 585 | `DE DL2XYZ PA1ABC RR73 SK` |
| FINAL 73 | PA1ABC → DL2XYZ | — | — | `DE PA1ABC DL2XYZ 73 SK` |

**CW.** Keep `DE <sender>` first for the [existing extractor](src/ScanlineStudio.Core.Cw/CwIdCallsignExtractor.cs). Its pattern accepts at most 15 characters and misses prefix forms such as `EA8/PA1ABC`. Preserve the full written call and allow manual entry. Send ordinary spaced letters, including S and K. The short form acknowledges by step, with no token or numeric echo. Require the complete grammar, end marker, valid calls, correct addressee and valid report. A truncated message may still provide an ordinary ID. CW by itself can propose a turn but needs explicit confirmation. Never rewrite custom CW text, change WPM, enable a disabled ID or replace sound-file ID behind the operator's back. Offer the structured CW preset explicitly.

### Retired FSK v1 · historical results only

The original experiment used pilot `0xD53`, version 1 and the same logical fields as v2, with a different physical layer. The [negative control](tests/ScanlineStudio.Application.Tests/GuidedFskAudioTests.cs) retains a fixed v1 report. These results explain why the v1 tones and CW combination were rejected.

**Keep the pilot offline.** At symbol offset 17 the test stream contains a six-symbol legacy narrow sync pattern when read least significant bit first. That identifies a risk, not an observed receiver lock. The [audio probe](tests/ScanlineStudio.Application.Tests/GuidedFskAudioTests.cs) sends no audio to a device. It feeds two MN73 pictures into Scanline at 11,025 Hz. Between them it inserts nothing, matched silence or the trial tones (100 ms at 2100 Hz, 22 ms at 1900 Hz, Manchester data and 100 ms at 2100 Hz). The test checks the second line-zero anchor against matched silence within one sample, and matched silence against the ordinary baseline within one sample.

| Offline check | Result | Scope |
|---|---|---|
| Ordinary RM12 transmission with FSK, CW or both | Identical samples for each guided and ordinary pair | Scanline encoder with simulated playback and radio |
| First picture with FSK alone or FSK, compact NR and CW | Both pictures reached their last row pair, ordinary calls and NR matched, no restarts | Scanline MN73 test, no CW transcript or pixel check |
| Local WAV export and readback, same three variants and two ID settings per mode | Second anchor relative to next picture start stayed at 14,924 samples for MN73 and 18,883 for Robot 36 | Twelve synthetic mono 16-bit PCM files, one sample rate, one receiver |

**CW coexistence failed a stress check.** Decode the first tail directly with `ClassicalCwDecoder`, starting at the empty-call FSK-enabled encode length minus 3,307 samples. With a second Robot 36 picture immediately after the trial burst, 12 seconds gave `DE W1AW` and 20 seconds gave no text. With equal silence in place of the burst, the 20-second result was `DE W1AW EE`. Removing the following picture restored exact text with and without the burst for 12, 15 and 20 seconds. Inserting a gap before the burst from 100 ms through 3 s did not reliably restore the 20-second result with the next picture present. No complete exchange was falsely recognized in the twelve-file check at 12 and 20 seconds.

These are deliberately overlapping audio windows. A [live session](src/ScanlineStudio.Application/SstvSessionService.CwId.cs) drops a still-open CW capture on the next mode lock. The test isolates decoder sensitivity and does not reproduce the live callback sequence. Test a bounded end to the Morse interval before adopting any trailing burst. Simply extending the capture window can make results worse.

For an independent check, import the standard, silence and trial files into each receiver offline with transmission disabled. Compare within each mode and ID setting. Expect W1AW, optional compact NR 123 and CW `DE W1AW`, then DL2XYZ. Record the program version, supported mode, decoded text and image, duplicate or spurious events, and whether the next frame was acquired. A receiver that cannot handle the ordinary control is inconclusive. Keep MMSSTV, YONIQ, QSSTV and older Scanline results open until measured. Obtain independent legacy capture fixtures as described in [the CW and FSK plan](fsk_cwid.md) before changing decoder defaults.

**Timing matters.** The 28 WPM report above takes 13.18 s including the 300 ms footer, ordinary six-character FSK call without NR and 11.47 s of Morse. Adding 6.60 s of new FSK and 222 ms of guards/start brings it to about 20 s before a reset gap. Show total airtime before Send. Use actual encoder sample counts, including filters, NR and tails, for preview, playback and completion. Give enhanced RX a separate bounded capture budget. Check long calls and slow speeds before keying. When over budget offer **Send standard** or a qualified single channel. Never clip a message, key again or silently change settings.

### Future live operation

**Compatibility policy.** Keep **Include exchange data** off by default in Options → Identification. This is separate from **Reply ID**. With it off, an FSK-ID reply contains ordinary identification and the report stays visible in the picture. Only a valid enhanced FSK offer or an explicit operator choice can enable enhanced replies. Ordinary configurable CW can also say `DE PA1ABC CQ K`. Never negotiate capabilities from CW alone. An FSK token confirms the exchange context only. For each optional channel require a specific capability indication or explicit operator selection. For the first experiments select the channel pair manually at both ends. With ordinary stations, missing capability or a lost extension, stay on the standard picture path. Keep passive detection optional. Treat all claims as untrusted. Confirm both IDs agree on shared fields before combining them. A missing channel leaves one labelled suggestion. An explicit conflict, incorrect echoed report, wrong token, unexpected step or a message addressed elsewhere cannot advance the exchange. No decoded data ever keys the radio.

## 4. Does Scanline need a better CW decoder?

**Fix capture and separation first. Keep the adaptive decoder as the baseline.** The current [CW window](src/ScanlineStudio.Application/SstvSessionService.CwId.cs) starts at estimated picture end, so the footer and FSK consume part of its 5–20 s (default 12 s). A separate enhanced listener should retain the full tail within a declared limit, mark reliable FSK boundaries, isolate likely Morse intervals and finish early on a complete message and end-of-transmission evidence. A timeout ends listening for metadata. It never signals a clear frequency.

### Offline experiment on this branch

I generated Scanline MN73 audio at 11,025 Hz using its analogue encoder, FSK call enabled, no NR, 1,000 Hz Morse and no experimental second FSK burst. Durations start at nominal picture end, including the footer. These are sample counts rounded to milliseconds.

| CW message | 28 WPM | 20 WPM |
|---|---:|---:|
| DE PA1ABC | 5.805 s | 7.343 s |
| CQ from the table above | 8.025 s | 10.451 s |
| Report | 13.179 s | 17.666 s |
| Confirm + report | 12.782 s | 17.111 s |
| Confirm + 73 | 12.822 s | 17.167 s |
| Final 73 | 12.029 s | 16.057 s |

A separate truncation check with sender PA1ABC and recipient DL2XYZ at 28 WPM returned `DE PA1ABC DL2XYZ UR 57I` at 12 seconds and the full `DE PA1ABC DL2XYZ UR 574 K` at 20 seconds. At five seconds the sender was misread as PA1AN. Plausible calls and good timing scores are insufficient evidence.

I also compared [ClassicalCwDecoder](src/ScanlineStudio.Core.Cw/ClassicalCwDecoder.cs) and [DeepCW at a0ec852](https://github.com/e04/deepcw-engine/tree/a0ec8524a6594ce563fe20bfad0f62eaf938e523) offline. Each row has 12 messages (the six above at both speeds) scored by exact full transcript after trimming. Each clip was 20 seconds with trailing silence. Mixed audio includes the ordinary FSK. For isolated audio I zeroed the first 18,853 samples after adding noise, a fixed 1.710 s cutoff derived from the FSK-only controls. That is an optimistic test of separation.

| White noise standard deviation relative to peak | Scanline mixed | DeepCW mixed | Scanline isolated | DeepCW isolated |
|---|---:|---:|---:|---:|
| None | 12/12 | 0/12 | 12/12 | 12/12 |
| 0.25 × peak | 12/12 | 0/12 | 12/12 | 11/12 |
| 1 × peak | 2/12 | 0/12 | 2/12 | 11/12 |

DeepCW often added characters before an otherwise correct DE. In six FSK-only controls it produced some text in all six mixed clips and one isolated clip. None was a complete exchange. Scanline returned empty text in all six controls both ways. These 42 synthetic inputs, each tested twice, measure neither RF performance nor false-accept rates in the field.

Reproduction notes — encode a flat RGB (128, 64, 200) frame, FSK sender identical to the DE call. Derive picture end from the empty-call, FSK-enabled encode length less 3,307 samples. For each speed (28 then 20), use table order then one PA1ABC FSK-only control. Draw independent Gaussian noise in row order per clip including zero scale, NumPy 1.26.4 `default_rng(42)`, float32 output, no clipping. Use the same samples for both decoders. The test scripts and inputs were temporary. The comparison used the upstream full model (SHA-256 `cd5ee38106348ad86a8f2d40ef1ce7dccea0d7f7fbfd0f2dee0fd1a8a28773ae`). Use the upstream Python example's linear resampling, full model, step/finalize logic and metadata with ONNX Runtime CPU 1.32.0. No external model or dependency is included in Scanline.

### Next decoder trial

The September project review ruled out bundling the old AGPL version and dropped the sidecar. Upstream now lists [MIT at this revision](https://github.com/e04/deepcw-engine/blob/a0ec8524a6594ce563fe20bfad0f62eaf938e523/LICENSE). Its [model metadata](https://github.com/e04/deepcw-engine/blob/a0ec8524a6594ce563fe20bfad0f62eaf938e523/model.onnx.json) covers 400–1,200 Hz. Scanline searches 100–3,000 Hz. [ggmorse](https://github.com/ggerganov/ggmorse) advertises automatic pitch detection over 200–1,200 Hz. [ditdah](https://github.com/yuvadm/ditdah) offers adaptive timing. Neither alternative has been benchmarked here.

1. Test the existing decoder with automatic separation, complete-tail capture, a second timing pass on doubtful characters and strict message parsing. Preserve ordinary free-text ID display. Do not repair a callsign by guessing the expected station.
2. Repeat the comparison behind [ICwIdDecoder](src/ScanlineStudio.Abstractions/Cw/ICwIdDecoder.cs) in a test harness. Include the extra FSK burst, off-frequency tones, QSB, QRM, missing letters, slash calls, overlapping stations, truncated IDs and negatives. Obtain the two real YONIQ captures in [BACKLOG H1](BACKLOG.md) and independent off-air recordings. Hold out entire operators and radios.
3. Score wrong recipients, false acknowledgements, incorrect digits, missed messages, latency, CPU and memory. Require zero false accepted exchanges on the negative regression set and no loss of normal ID accuracy. Report sample sizes and uncertainty. Only consider an optional local second pass if it improves held-out exact exchanges without increasing wrong suggestions. Recheck provenance, notices, model and runtime packaging on all platforms before any dependency decision.

## 5. Implementation order and acceptance

| Slice | Work | Evidence to move on |
|---|---|---|
| 1 · Guided cards | In Application, add a pure exchange state machine with caller and responder paths. In UI, add a dispatcher-owned view model, setup and dry run in [GuidedQsoPaneView](src/ScanlineStudio.UI/Views/GuidedQsoPaneView.axaml). Use [built-in cards](src/ScanlineStudio.Application/QsoCardLayout.cs) or saved layouts. | Both roles finish with ID decoding off. Changing templates preserves fields. Normal manual TX, dirty work and default settings survive. |
| 2 · Live exchange | Connect live candidates, report provenance, approved sends, recovery and [one log draft](src/ScanlineStudio.UI/ViewModels/LogbookPaneViewModel.Contact.cs). Add measured suggestions separately as evidence permits. | Wrong station, stopped TX, late IDs, conflicting values, old files, resends and unsaved log edits cannot change the confirmed exchange. |
| 3 · Interoperability lab | Specify both formats, exact timing budget and test vectors. Test RX-only parsing and WAV-only TX before enabling any new RF path. Run the decoder trial. | Independent captures and implementations agree. Publish the experimental specification, compatibility matrix and failures. |
| 4 · Opt-in enhanced operation | Pass immutable per-send options through Application to the existing encoder. Reuse playback, cancellation and PTT safety. Add EN/DE settings, help and recovery messages. | Two-station tests in both roles, with mixed software, each channel separately and both together. Leave any failing combination unavailable. |

### Rules that keep the right station on screen

- Keep one active exchange in memory. Persist template preferences only. Track role, locked calls, selected pictures, expected step, sent and received reports with provenance, optional token, draft revision and send attempt. Each step cycles through waiting, reviewing and sending. **Change step** requires a deliberate choice. **End QSO** clears the exchange without saving or transmitting. Never resume armed after restart.
- [WAV replay shares the live decoder](src/ScanlineStudio.Application/ISstvSessionService.cs). Track live/file/test origin and source generation at the feed. Exclude mixed-source pictures and tails. Capture the nonzero reception sequence synchronously at mode detection. Join history by live `ReceptionId`, pin the persistent picture ID and revalidate after awaits. A restart signal alone is ambiguous. A late save, CW decode, lookup or another caller cannot retarget a card. Manual correction wins. Prefer ordinary FSK over CW for an untouched call. Reject self and ambiguous IDs.
- Prepare only from a completed analogue picture. Keep the selected peer, picture and reports across later [ContactReception](src/ScanlineStudio.UI/ViewModels/ReplyContact.cs) instances. Use the latest explicitly accepted frame for an inset unless the operator pinned another. Preserve a manual path if saving fails. Never infer a received report from legacy `ReceivedReport` without identifying its source.
- Freeze image, fields, RF settings summary, mode, IDs, revision and attempt before sending. Recheck after asynchronous preparation and on settings or auto-follow changes. Invalidate stale previews. Route every assisted send through [TxControls](src/ScanlineStudio.UI/ViewModels/TxControlsPaneViewModel.cs) and [session TX](src/ScanlineStudio.Application/SstvSessionService.Transmit.cs). Add one correlated outcome for CQ as well as replies. Existing `ReplySent` alone misses CQ. Advance once on matching success only. Stop, SWR cutoff, cancellation, failure or unrelated TX leave the card available for review. Never equate local success with remote acknowledgement.
- No changes on audio callbacks beyond bounded handoff. Decode off the audio/UI threads. Coalesce live telemetry, buffer ordered exchange events in a bounded queue and suspend suggestions on overflow. Cancel stale work on source change or disposal. UI uses Application services, DI and localized strings. Add source-generated `[LoggerMessage]` events for commands, I/O and failures. No raw audio in logs.
- Test default-off audio byte-for-byte against the baseline. For enhanced operation compare ordinary image, ID, NR, CW, false triggers, duplicate log effects and acquisition of the immediately following frame on older Scanline, MMSSTV, YONIQ and QSSTV. Record exact versions and mode support. Include short, long, narrow and AVT pictures, no ID, custom CW, sound-file ID, all NR variants, partial tails and different sample rates. Use independent WAV captures, documented tolerances and rounding, plus two plan reviews and staged code audits for DSP or threading changes. No compatibility claim until measured.

**Responder checks.** Start a fresh profile and confirm FSK-ID on turns 2 and 4, even after a dual-ID CQ. Repeat with CW-ID and Both. Check that changing the incoming ID never changes the saved preference, that the preview matches the actual transmitted channels and that ordinary peers receive no experimental burst. Verify disabled and custom ID settings remain intact.

**First operator trial.** Let one person call CQ and a second answer using only the ordinary image. Introduce a second caller, a wrong CW digit, a stopped send and a changed report. Then reverse roles. Each operator should be able to say who will receive the next picture, what it will say and which report will be logged without opening settings. Repeat with enhanced metadata. Record corrections, inadvertent sends, time to prepare and time on air separately.
