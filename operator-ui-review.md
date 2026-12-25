# Scanline Studio at the radio

**First priority — let me answer a CQ with my own prepared picture.** I should be able to read a call as the picture comes in, correct it once, give a report, send my card and log that exchange. Another picture arriving should never change who I am working.

This is a walkthrough of `0.9.4-beta` at `8127db57`. I checked the [guide](assets/help/index.html), [closed transition plan](ui_transition_plan.md), [backlog](BACKLOG.md), local UI and template specs, repository screenshots, Avalonia bindings, commands, tests and selected legacy handlers. The recommendations are design proposals. Timings and operator preferences still need a live trial.

## What I would put on screen

Keep the four tabs, large pictures, permanent VFO, favourites, visible **Stop TX**, mode buttons and keyboard template recall. Reuse the top of the right-hand Receive panel and the existing QSO Fill area on Transmit. These sketches show the changing controls only.

```text
RECEIVE  ·  beside the incoming picture
  Their call  [PA0ABC      ]  FSK
  Worked      20 m · 18 Oct
  Martin M1   0:28 left
  [Prepare reply]  [Log entry…]
  [Lookup QRZ]     [Picture actions ▾]

TRANSMIT  ·  alongside the outgoing preview
  Reply to PA0ABC       RX Martin M1 · 0:14 left   [View RX]
  Their call [PA0ABC]   RSV sent [575]   Their grid [JO22]
  TX Martin M1 · 114 s  PTT via CAT               [TRANSMIT]

AFTER TX  ·  same place, no forced change of tab
  Sent to PA0ABC · 14:06 UTC     [Prepare 73]  [Log entry…]
  SSTV listening                                    [View RX]
```

The last line reflects actual receiver state. The countdown describes picture progress only. The operator decides when the channel is clear and when to transmit.

## 1. Separate answering a station from reusing a picture

Today **Export frame…** gets the primary button even though completed pictures already go into Gallery. **Copy to TX** takes the received pixels as the source and is unavailable with a prepared card open. TX also has **Last RX image** for inserting an image into a layout. Neither action means “address my card to that station.” See the [Receive controls](src/ScanlineStudio.UI/Views/MainWindow.axaml#L763), [source guard](src/ScanlineStudio.UI/ViewModels/TxControlsPaneViewModel.cs#L1036) and [insert action](src/ScanlineStudio.UI/Views/TxImageEditorPaneView.axaml#L2268).

- Make **Their call** editable where the call is shown. Today the [readout](src/ScanlineStudio.UI/Views/MainWindow.axaml#L958) and [Override callsign](src/ScanlineStudio.UI/Views/MainWindow.axaml#L1031) share a value but are separated by metadata. Keep worked-before and the ID source beside it. Accept a typed call even without FSK, CW or QRZ.
- **Prepare reply** carries the selected call, grid when known, and source reception into the open editor. Keep the photo, crop, layout and undo history. With a blank editor, offer the existing [Reply starters](src/ScanlineStudio.Application/DefaultTemplateSeeder.cs#L181) and pinned templates. If the card has no call field, say so. Never key the rig on template recall.
- Keep **Use as background** and **Insert as inset** distinct. Offer the same verbs from Gallery. Keep **Abort RX** and **Record** directly reachable. Put export and WAV replay with picture tools.
- Use **View RX** to check the incoming picture while composing. Show remaining RX time separately from TX duration. If Auto skips a width change, say why and offer a deliberate mode change. Keep manual and HamDRM selections intact. [Auto-follow rules](src/ScanlineStudio.UI/ViewModels/TxControlsPaneViewModel.cs#L973)

### Why an explicit reply matters

The [blank editor opens at startup](src/ScanlineStudio.UI/ViewModels/MainViewModel.cs#L212). Contact values are [copied when an editor opens](src/ScanlineStudio.UI/ViewModels/TxImageEditorPaneViewModel.cs#L593) and [survive template recall](src/ScanlineStudio.UI/ViewModels/TxImageEditorPaneViewModel.TemplateIo.cs#L260). Simply switching to TX can therefore leave the previous call on a new reply.

Use an explicit, undoable transfer. If a different station is already on the card, show **Replace PA0ABC with DL1XYZ?** Clear the old station’s grid and report on replacement. Preserve them for the same station’s 73. A late conflicting ID should be offered as a correction. Keep incoming IDs in Stations heard. Temporary reply details are enough. Operators who use an external logger should never need to open Logbook to reply.

Legacy YONIQ protected a nonempty call during an active QSO and used the same call and reports for overlays and logging. Verified in the local CP932-decoded `Main.cpp`, lines 3629–3636, 8412–8445 and 10694–10725. This restores that useful behavior within Scanline’s existing template design.

## 2. Make receiver state trustworthy from every tab

The [header and footer](src/ScanlineStudio.UI/ViewModels/RadioStatusViewModel.cs#L653) disagree when capture is off and idle. The footer still says **Receiving**. With capture running, [SSTV search can stay paused](src/ScanlineStudio.Application/ISstvSessionService.cs#L74) across TX while the waterfall moves. Both surfaces can look healthy.

| Actual condition | Show in both places | Immediate action |
|---|---|---|
| Capture stopped | RX off | Start RX |
| Capture failed | RX audio unavailable | Open Audio settings |
| Capture running, SSTV paused | SSTV paused | Resume SSTV |
| Searching automatically | SSTV listening | Pause SSTV |
| Mode held | M1 held | Release |
| Picture arriving | Decoding M1 · 0:28 left | View RX |
| Local TX or Tune | Transmitting or Tuning | Stop TX |

Keep capture and decoder controls independent. Keep HamDRM activity visible separately because it has its [own audio subscription](src/ScanlineStudio.Application/SstvSessionService.ReceiveDrm.cs#L248). Correct the [English](assets/locale/en.json#L139) and [German](assets/locale/de.json#L139) tooltips that deny mode lock. Explain **Click to start decoding now · Right-click to hold**.

## 3. Log what was exchanged

**Try this case.** Set the default report to 595, change the outgoing reply to 575, then open a log entry from Receive. The [TX fill value](src/ScanlineStudio.UI/ViewModels/TxImageEditorPaneViewModel.TemplateVariables.cs#L139) and [log prefill](src/ScanlineStudio.UI/ViewModels/LogbookPaneViewModel.cs#L455) are independent. The form can propose 595 sent. It can also propose 595 received without a decoded report.

- Carry the report from the successfully sent reply for that contact. Label suggested defaults and keep received NR/RST separate. A stopped or failed send proves nothing about what was exchanged.
- Use **Log entry…** for opening a draft and **Save QSO** for writing it. Gallery’s **Open in log** opens a [linking dialog](src/ScanlineStudio.UI/ViewModels/RxHistoryPaneViewModel.cs#L1341). Call it **Link to QSO…**. Protect an unsaved log edit before replacing it. The [current reset is intentional](tests/ScanlineStudio.UI.Tests/PaneViewModelTests.cs#L9540), so that change needs an explicit product decision.
- Allow early preparation. [Log entry is available at mode detection](src/ScanlineStudio.UI/ViewModels/RxImagePaneViewModel.cs#L2624), but the [history ID arrives later](src/ScanlineStudio.UI/ViewModels/RxImagePaneViewModel.cs#L2181). The [draft takes a snapshot](src/ScanlineStudio.UI/Views/MainWindow.axaml.cs#L854). Show **Picture pending** and attach only the matching saved frame. Offer a clear unlinked save if reception is abandoned.
- Show **End now (UTC)** beside the [full timestamp](src/ScanlineStudio.UI/Converters/UtcTimestampTextConverter.cs#L21). Keep frequency and rig mode editable without CAT. Distinguish frame frequency from a live fallback after retuning. Save only on request, preserving existing forwarding and duplicate checks.

## 4. Smaller changes worth shipping early

| Moment | Change |
|---|---|
| First listen | Link the existing [audio error](assets/locale/en.json#L67) straight to device selection and retry. Let a listener receive before configuring CAT, identity or QRZ. |
| First CQ | Offer **CQ**, **Reply** and **73** as shortcuts to existing templates. Keep custom slots 1–9. Make a missing callsign point to the existing Station shortcut. |
| Checking the card | Show **Their call**, **Their grid** and **RSV sent** in place of [raw variable keys](src/ScanlineStudio.UI/Views/TxImageEditorPaneView.axaml#L3142). Keep custom keys. The [guide](assets/help/index.html#L498) says unfilled fields show blank, but [absent values can render literally](src/ScanlineStudio.Application/MacroTextResolver.cs#L196). Highlight the missing field before transmit and correct the guide. |
| Checking the rig | Keep the chosen Pwr label and add “TX audio level” help. Label radio readback **RF PWR**. Show the configured keying method beside Send, including **No CAT keying** when appropriate. A CAT connection alone does not confirm PTT. |
| Repeating a picture | Rename **Resend** to **Transmit again now**. It [sends the historical frame](src/ScanlineStudio.UI/ViewModels/TxControlsPaneViewModel.cs#L2254) even when a different card is open. |

## How to validate the priorities

First fix the contradictory RX indicators and mode help. Then prototype **Prepare reply** and the transfer into Logbook. Compare the current flow with the prototype using recorded receptions and a simulated transmitter.

1. A listener without CAT starts with the wrong audio input, fixes it and receives a picture. Can they distinguish silence, paused search and capture failure?
2. A returning operator has a card ready, reads a call before FSK arrives, sends 575 and prepares 73. Can they finish without retyping the call, replacing their photo or opening Logbook early?
3. A second station appears before the first QSO is logged. Check the recipient, sent report, UTC, frequency and linked picture. Repeat with a conflicting ID and an aborted reception.
4. Repeat at 1280 × 720 with Large text in German and English. Verify that Stop TX, callsign, report and reply remain reachable without scrolling through diagnostics.

Measure time to a correct preview, repeated typing, tab switches, and wrong-call or wrong-picture errors. Treat any unintended transmit or overwritten draft as a failed trial.
