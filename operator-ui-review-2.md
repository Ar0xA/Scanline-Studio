# Scanline Studio at the radio · second workflow review

**Keep the four tabs. Make the prepared card easier to use.** Once I have designed a reply, the next contact should take a callsign, a picture choice and a report. I should be able to do that without editing layers, moving a picture or saving another template.

Reviewed `6764848c` after the [first review](operator-ui-review.md). I rendered Avalonia windows with simulated services in English at Normal size and German at Large. I measured the Receive layout at three sizes, exercised the main commands and read the matching handlers. The examples below distinguish observed behavior from design proposals. No RF, live devices, operator survey or native desktop input trial was involved.

## 1. The missing part of the template workflow

**YONIQ remembers where the other station's picture goes.** It can save a picture element whose source is History. Selecting another history thumbnail changes what is drawn there. The operator can also drag from History to create an inset at the drop point. These are two different operations. The reusable element is the bigger time saver.

I checked the local YONIQ sources under `yoniq-old/YONIQ-main/` using CP932 for the relevant code. The comparison uses the handlers, independent of the localized captions.

| Operator action | Verified YONIQ behavior |
|---|---|
| Draw a picture box once | `Main.cpp` 8860–8865 and `PicSel.cpp` 203–219 set up the picture tool and source. `Draw.cpp` 3308–3344, 3493–3501 and 3729–3788 show that type 0 redraws from History. The saved element keeps geometry, shape and adjustment. Only nonzero types embed the bitmap. |
| Pick another picture | `HistView.cpp` 242–285 selects a thumbnail on mouse down. `Main.cpp` 6275–6289, 13292–13324 refresh the history picture and template. Writing a new history entry also selects the newest picture at 10979–10990. This is a history selection, independent of any particular callsign. |
| Place a new inset or recall a whole card | `Main.cpp` 9344–9433 offers six initial inset sizes and adds a picture at the drop location. Lines 9591–9600, 9643–9666 and 9741–9755 show stock double-click, template pages and optional composite previews. |

[MMSSTV's operator guide](https://github.com/n5ac/mmsstv/blob/master/EMMSSTV.TXT) also describes a picture tool for History, a stock area for designs, and the choice to load a photo together with its associated template. This is evidence for a familiar workflow. Which controls people prefer still needs an operator trial.

### What happens in Scanline

I loaded a photo and **Reply – RST banner**, inserted a reception, moved the inset to the lower right, saved a custom template, changed reception and recalled the custom template.

- The original photo and text survived insertion. The six existing elements became seven. The inset started centred at 50%, 50%, with 30% width and height.
- Recall brought the inset back at the saved 76%, 64% position as a file asset. **Insert as inset** added a second picture in the centre. Repeating the operation can put one image directly over another.
- Choosing **Reply** again prompted about unsaved edits. Accepting loaded the starter, removed both insets and kept the base photo. **Prepare reply** associates a contact. **Reply** loads a design. The labels make them sound like two steps of one action.
- With no picture, Receive's inset command switched to TX and added nothing. Gallery's inset button was enabled without a selection and did nothing. During decode, **Last RX image** can capture a partial picture.

The [snapshot decision](spec/15-template-designer.md#L182) protects an operator's card when another station appears. Keep it. The [insertion code](src/ScanlineStudio.UI/ViewModels/TxImageEditorPaneViewModel.ElementAdd.cs#L242) adds a [new layer](src/ScanlineStudio.UI/ViewModels/TxImageEditorPaneViewModel.ElementAdd.cs#L486), [persistence copies the pixels](src/ScanlineStudio.UI/ViewModels/TemplateElementPersistenceMapper.cs#L91) and [recall restores the copy](src/ScanlineStudio.UI/ViewModels/TemplateElementPersistenceMapper.cs#L165). [Template recall replaces the overlay](src/ScanlineStudio.UI/ViewModels/TxImageEditorPaneViewModel.TemplateIo.cs#L253). Both [default replies](src/ScanlineStudio.Application/DefaultTemplateSeeder.cs#L181) lack a reusable RX picture field.

### What I would put on Transmit

Keep the existing editor. Put the items used for every contact around the preview, with the layout tools available when editing. At 1280 × 720 the first several empty pin targets take up most of the visible template list. Show populated designs first, with an explicit **Pin current** action. Preserve numbered slots and their keyboard assignments.

```text
Templates   [CQ] [Reply + picture] [73] [My templates ▾]    [Edit layout]
            [favourite 1] [favourite 2] [favourite 3] …      [Change photo…]

                   Outgoing preview                 Recent RX
                                                    [PA0ABC 14:06]
                                                    [DL1XYZ 14:02]

Their call [PA0ABC]   RSV sent [575]   Their picture [PA0ABC 14:06 ▾]
[View RX]  [Log entry…]                               [TRANSMIT]
```

1. **Design once.** Add a **Their picture** frame in the editor or mark an existing inset as one. Save its position, size, fit, rotation and layer order. Save ordinary images exactly as today. Include a ready-made **Reply + picture** for first use.
2. **Answer once.** **Prepare reply** keeps the operator's current design. If it has that frame, fill it from the same reception used for the call. If the operator picks the layout afterwards, fill it from that same contact. While waiting, show **Picture pending**. An aborted reception leaves it empty. Never substitute another station's picture.
3. **Choose deliberately.** A thumbnail click previews it. **Use for reply** or dropping it on the frame replaces the contents in place, with one Undo. Show call and UTC, flag a different call, and keep the recipient unchanged. Provide **Add as inset** for a separate, fixed picture. Disable unavailable actions in Receive and Gallery.
4. **Protect the preview.** A later reception or Gallery selection must never silently change the addressed card. Keep an explicit manual choice through a late completion and the 73. Exclude empty-frame guides from transmitted pixels. Keep the existing single Transmit action and permanent Stop TX.

**Smallest useful change first** — let a selected image take **Replace with this RX** while retaining its geometry. Then add the reusable field. Existing saved photos and received-image snapshots must remain fixed unless the operator opts in.

## 2. Controls that can surprise an operator

These are the fixes I would prioritise alongside the template work.

| Priority | What I observed or verified in code | Recommended change |
|---|---|---|
| 1 · Stop and Tune | During simulated TX I opened **Edit list…**. [Favourites opens modally](src/ScanlineStudio.UI/Views/MainWindow.axaml.cs#L1189) with no Stop action. The main window owns the only Stop. **Tune** remained enabled during TX and **Transmit** during Tune. The [session rejects overlap](src/ScanlineStudio.Application/SstvSessionService.Transmit.cs#L259). Stop worked in the unobstructed main window. | Keep Stop reachable while busy, including inside any blocking dialog. Disable conflicting starts and keep the active Stop available. Test on a desktop with simulated TX. |
| 1 · Draft loss | With DL1XYZ and notes in a new draft, selecting PA0ABC immediately replaced both fields. [Row selection and New](src/ScanlineStudio.UI/ViewModels/LogbookPaneViewModel.cs#L391) bypass the [draft replacement check](src/ScanlineStudio.UI/ViewModels/LogbookPaneViewModel.Contact.cs#L32). | Let a click inspect a record while preserving the draft. Ask before discarding actual edits on Edit, New or exit. |
| 1 · Save | With only a background photo, toolbar **Save** created a zero-element template in the simulated store and cleared the dirty indicator. [Template save persists overlays](src/ScanlineStudio.UI/ViewModels/TxImageEditorPaneViewModel.TemplateIo.cs#L126). [Ctrl+S](src/ScanlineStudio.UI/ViewModels/MainViewModel.cs#L557) staged the TX image in memory. In Gallery and Logbook it targets the live RX export if available. | Label **Save template**, offer **Export outgoing picture…** beside the preview and explain **Include photo** using the existing backdrop feature. Prevent accidental empty saves. Make Ctrl+S follow the visible save action and never export an unrelated picture. YONIQ's TX picture save is in `Main.cpp` 10200–10213. |
| 1 · RX mode | [Pressing the active mode again](src/ScanlineStudio.UI/ViewModels/RxImagePaneViewModel.cs#L1465) forces a fresh start. [The decoder resets reception state](src/ScanlineStudio.Core.Sstv/AnalogFmSstvDecoder.Requests.cs#L761). YONIQ `Main.cpp` 6114–6119 skips an identical mode while synchronized. With capture off, Scanline mode clicks silently return. | Leave a healthy same-mode decode alone. Offer **Restart M1** explicitly and show **Start RX** when capture is off. Keep the existing hold/release path. |
| 1 · Gallery selection | With one unflagged picture, **Flagged** showed zero results. **Latest** then selected that excluded picture and enabled Export and Delete in the details panel. [Latest reads all loaded entries](src/ScanlineStudio.UI/ViewModels/RxHistoryPaneViewModel.cs#L966). | Choose the first visible match and scroll it into view. Clear details and disable actions when there are no matches. Add callsign to [mode and note search](src/ScanlineStudio.UI/ViewModels/RxHistoryPaneViewModel.cs#L639). |
| 2 · Send readiness | A photo-only transmission reached the fake session with the station call unset. The warning for missing template fields is advisory. [TX readiness](src/ScanlineStudio.UI/ViewModels/TxControlsPaneViewModel.cs#L2022) does not check identity. | Put **Set my call** and missing field names at the send button. Explain exactly what will be sent. Allow deliberate picture-only operation. No new setup requirement for listening. |
| 2 · Picture navigation | [Double-clicking the live image](src/ScanlineStudio.UI/Views/MainWindow.axaml.cs#L1299) opens the [last completed picture](src/ScanlineStudio.UI/ViewModels/RxImagePaneViewModel.cs#L239), or nothing during the first reception. YONIQ has separate history, RX and TX zoom handlers in `Main.cpp` 10877–10896. | Enlarge the picture clicked. Label live and completed views. In Logbook add **View picture** for a linked QSO, as in [MMSSTV](https://github.com/n5ac/mmsstv/blob/master/EMMSSTV.TXT). |
| 2 · Feedback | [Gallery re-decode](src/ScanlineStudio.UI/Views/MainWindow.axaml.cs#L856) leaves the operator in Gallery with errors displayed on Receive. The [TX ERROR lamp](src/ScanlineStudio.UI/Views/MainWindow.axaml#L1951) also lights for [image loading or file save failures](src/ScanlineStudio.UI/ViewModels/TxControlsPaneViewModel.cs#L2332). | Show progress and errors where the action started. Offer **View decode** and reserve TX ERROR for an actual transmission failure or cutoff. |

## 3. Placement and setup

**Make the complete received picture fit before showing extra diagnostics.** The [fixed 810-unit column](src/ScanlineStudio.UI/Views/MainWindow.axaml#L629) and [auto-width picture](src/ScanlineStudio.UI/Views/MainWindow.axaml#L804) compete with the previous frames. Measurements in English at Normal size before scrolling follow. These are Avalonia layout units.

| Client size | Picture height visible | Horizontal fit |
|---|---:|---|
| 1920 × 1032 | 580 of 580 | Fits |
| 1366 × 768 | 342 of 580 | Picture fits, little space for history |
| 1280 × 720 | 294 of 580 | Right edge extends 62 units past the viewport |

Let the waterfall collapse to a narrow strip and move history below the image when space runs out. Keep **Abort RX**, **Record** and **Prepare reply** visible. Test all four corners of the picture against the scroll viewport, including the bottom callsign and report.

**Put Open and Change photo beside the outgoing picture.** At 1280 × 720, Browse started at y=735 in English and y=803 in German Large. [File → Open image](src/ScanlineStudio.UI/ViewModels/TxControlsPaneViewModel.cs#L1263) loaded the TX background while leaving me on Receive. Once loaded, [Browse and Stock become disabled](src/ScanlineStudio.UI/ViewModels/TxControlsPaneViewModel.cs#L1085). Dropping a file adds an [overlay](src/ScanlineStudio.UI/ViewModels/TxImageEditorPaneViewModel.ElementAdd.cs#L582). Use **Open TX photo…**, reveal the resulting card, and let **Change photo…** swap the base in one undoable step. Keep **Add image** distinct. Remove the [second Undo/Redo pair](src/ScanlineStudio.UI/Views/TxImageEditorPaneView.axaml#L137) and let the toolbar wrap. With unsaved edits in German Large, the Save button began at x=1405 in a 1280-wide window.

**Separate status from actions.** The [header button](src/ScanlineStudio.UI/Views/RadioHeaderView.axaml#L440) can say Listening, Paused, Tuning or Transmitting. Clicking it always toggles capture. Give capture an explicit **Start RX / Stop RX** action beside a read-only state. Keep SSTV pause separate. Keep the VFO and favourites in place.

**Make persistence obvious in Options.** Put **Connect** after the applicable tests. [Connect calls the full settings save](src/ScanlineStudio.UI/ViewModels/OptionsWindowViewModel.Radio.cs#L209), including unrelated edits on other tabs. Label the scope. [TX audio levels persist independently](src/ScanlineStudio.UI/ViewModels/OptionsWindowViewModel.TxVolumeAndTune.cs#L57), so mark them as live. Distinguish **Apply this folder** from **Apply all**. Keep the dialog open on a [failed folder change](src/ScanlineStudio.UI/ViewModels/OptionsWindowViewModel.LoadSave.cs#L505) and show which change failed.

## 4. Trial before redesign sign-off

Ask a returning operator to reply to A with a prepared card, include A's picture, switch to a 73, inspect B's newly arrived picture and log A. Repeat with A still decoding and with a saved Gallery picture. Count manual placements, retyped fields, silent no-ops and corrections. Aim for zero manual placements on a prepared design. Check that the call, report, inset, linked picture and sent preview all refer to the intended exchange. Repeat at laptop size in both languages and try Stop from every window that can open while sending.

## 5. Dependency check · 26 December 2026

**Avalonia 12.2.2 is available for .NET 8.** All nine direct Avalonia packages in this solution are on 12.1.3. NuGet lists [12.1.6](https://github.com/AvaloniaUI/Avalonia/releases/tag/12.1.6) as the patch option and [12.2.2](https://www.nuget.org/packages/Avalonia/12.2.2) as the latest stable version. I would test 12.2.2 as one isolated update across the desktop, Wayland, rendering, theme and headless test packages. Rerun the layout and keyboard checks above. The fixed dimensions and command routing are in Scanline's code.

I checked the existing restore across 39 projects using .NET SDK 10.0.401 and NuGet.org with `dotnet package list --project ScanlineStudio.sln --no-restore` and the separate options `--outdated`, `--outdated --highest-minor`, `--outdated --highest-patch` and `--vulnerable --include-transitive`. Versions below are candidates. No package or native binary changed and I haven't built against these newer versions.

| Dependency | Current → available | Assessment |
|---|---|---|
| [CommunityToolkit.Mvvm](https://www.nuget.org/packages/CommunityToolkit.Mvvm) | 8.4.2 → current | Keep. |
| [ImageSharp](https://www.nuget.org/packages/SixLabors.ImageSharp/3.2.1), [Drawing](https://www.nuget.org/packages/SixLabors.ImageSharp.Drawing/2.2.0), [Fonts](https://www.nuget.org/packages/SixLabors.Fonts/2.2.0) | 3.1.12 → 3.2.1, 2.1.7 → 2.2.0, 2.1.3 → 2.2.0 | Same-major candidates. [3.2.0 added security fixes and licence enforcement](https://github.com/SixLabors/ImageSharp/releases/tag/v3.2.0). Respect the [existing decision](BACKLOG.md#L400) pending a Release-build and licensing check. Compare rendered cards and fonts. |
| [Microsoft.Data.Sqlite](https://www.nuget.org/packages/Microsoft.Data.Sqlite/8.0.34) | 8.0.10 → 8.0.34 | Stay on the project's 8.x line for comparison. Check the native SQLite dependency separately. |
| [System.Reactive](https://www.nuget.org/packages/System.Reactive/6.1.0), [Tmds.DBus.Protocol](https://www.nuget.org/packages/Tmds.DBus.Protocol/0.95.2) | 6.0.1 → 6.1.0, 0.94.1 → 0.95.2 | Also available as smaller updates to 6.0.2 and 0.94.2. |
| [miniaudio](https://github.com/mackron/miniaudio/releases/tag/0.11.26), [OpenJPEG](https://github.com/uclouvain/openjpeg/releases/latest) | 0.11.25 → 0.11.26, 2.5.4 → current | The project bundles these separately from NuGet. Keep audio changes separate from UI verification. |

Other same-major candidates include Logging.Abstractions 8.0.3, Microsoft.NET.Test.Sdk 17.14.2, xUnit 2.9.3 for the v2 projects and coverlet.collector 6.0.4. Keep test tooling changes separate.

**Advisories.** NuGet flagged six advisories for [ImageSharp 3.1.12](https://www.nuget.org/packages/SixLabors.ImageSharp/3.1.12) and one for [SQLitePCLRaw.lib.e_sqlite3 2.1.6](https://github.com/advisories/GHSA-2m69-gcr7-jv3q) in the Host dependency graph. These are package matches. The prior ImageSharp review covered a specific received-file path. Recheck the current findings by usage before inferring exposure. The SQLite advisory lists no patched version of that package. Verify the resolved native library before claiming a fix. The additional [System.Net.Http](https://github.com/advisories/GHSA-7jgj-8wvc-jh57) and [RegularExpressions](https://github.com/advisories/GHSA-cmhx-cq75-c4mj) matches were confined to test projects.
