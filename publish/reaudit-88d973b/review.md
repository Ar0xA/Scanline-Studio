# Guided QSO follow-up audit · 29 December 2026

**Hold live Guided TX on 88d973b.** Use simulation with the radio disconnected. I reproduced an automatic CQ immediately after a valid FSK-ID, a manual key command surviving its timeout, and a retry path while PTT release remained unconfirmed.

Reviewed the 22 commits from c6d1761b to 88d973bd on feature/guided-qso-auto, covering 77 files. Three independent read-only reviewers covered CAT, receive evidence, and UI/localization. I checked the combined behavior in an isolated export. All keying used fakes. The audit found gaps left open by the fixes, including pre-existing manual behavior. It does not establish that each problem was introduced in these commits.

## Release blockers

### 1. Automatic CQ can key 250 ms after decoding another station

**Reproduced with the production SSTV decoder.** ReauditRealFsk rendered an ordinary W1AW FSK-ID, fed it in 2,756-sample blocks at 11,025 Hz through RestartableSstvDecoder and kept fake CAT at −50 dB relative to S9. The decoder raised W1AW on tick 19. On tick 20 GuidedChannelWatch reported Ready and the fake radio received ON, then OFF. An injected NR-only event and a capture overrun also left the channel Ready and allowed playback. This matters when an S-meter misses traffic.

SstvSessionService.cs:323–335 only samples active picture decoding around each push. AnalogFmSstvDecoder.HeaderAcquisition.cs:178–195 intentionally publishes station IDs without locking a picture mode. GuidedChannelWatch.cs:137–168,181–214 has no separate veto for that activity. The capture counter can change while callbacks remain timely.

**Fix first.** Restart the quiet interval on decoded FSK or NR activity and on lost input. Publish a nonblocking loss counter from the producer. Avoid polling a potentially blocking capture-device property under the key lock. Invalidate an already sealed permit on these events. Preserve the ordinary ID stream and its scan behavior. Require five new continuous quiet seconds in the regression tests.

### 2. A manual Guided key request can outlive its approval

**Reproduced.** Block the first manual key request, retune from 14.230 to 14.233 MHz, then release the queue. The fake recorded ON, playback and OFF without a new review. Holding the key past a shortened 350 ms watchdog returned TimeoutException before the gate opened. The fake allowed OFF to overtake ON and recorded OFF then ON. That order is specific to the fake. A serialized backend can instead briefly key before processing the waiting OFF.

**Backend cross-check.** The actual Hamlib protocol with a fake native interface held a retune inside its lock. An ordinary queued key reached the retuned frequency. The guarded call refused it. Both Hamlib and rigctld also passed successful guarded ON/OFF tests.

SstvSessionService.Transmit.cs:500–538 passes the callback only to automatic sends. WaitAsync stops the caller waiting without cancelling the underlying manual command. The normal watchdog is five seconds in SstvSessionService.cs:792. HamlibRadioProtocol.cs:310–326 and RigctldClientProtocol.cs:264–281 accept ordinary PTT without the guard.

**Fix.** Bind manual Guided approval to the reviewed rig, frequency, mode and control revision through the serialized ON operation. Revoke expired or cancelled queued keys. Keep emergency OFF available. Preserve manual operation without a CAT-controlled rig and keep the five-second automatic policy separate.

### 3. PTT release uncertainty can be bypassed or cleared by a different radio

**Reproduced at the UI boundary.** After progress and a PttReleaseUnconfirmedException, the Guided pane blocked its own retry. Transmit history still accepted the failed frame and called the session a second time with the warning active. TxControlsPaneViewModel.cs:2238–2244,2305–2322 records and resends it through ordinary TX. The service guard at SstvSessionService.Transmit.cs:302 is automatic-only. This required a manual click.

**Reproduced across attempts.** Simulate failed OFF on A, switch to B, manually send and receive a successful OFF on B, then switch back to A. An aborted preparation on A no longer retried its outstanding OFF. The test recorded ON(A), ON(B), OFF(B). PttSafetyCoordinator.cs:125–148 retains one global failure flag. SstvSessionService.PttSafety.cs:33–45 checks identity within one attempt.

**Additional limits from source review.** Reset clears the UI warning at GuidedQsoPaneViewModel.cs:384–390. ReleaseFailed is set before awaited RX recovery at SstvSessionService.Transmit.cs:753–769, delaying notification. A rigctld protocol object can survive a socket change. The two-session test reproduced OFF succeeding after reconnect with the same object. Whether the endpoint serves a different physical radio is unverified. RadioController.cs:395–396 identifies the protocol object, not the socket generation.

**Fix.** Retain failed release state with its connection owner across attempts. Warn immediately, block new key requests and resends until recovery, and keep Stop/OFF usable. A different radio's acknowledgement should never clear the prior fault. Test reset, reconnect, failure during preparation, and history replay.

## Other high-priority findings

### 4. Pending CW evidence can be discarded or associated across an input gap

**Reproduced with a deterministic CW decoder double.** After a picture and FSK-ID at about two seconds, five quiet seconds allowed a reply before the default 12-second CW window closed. No CW decode was invoked. In the control run, continuing reception produced a conflicting CW call and invalidated the permit. Separately, a 1.25-second input gap before the CW samples still allowed W1AW to populate the previous image. This tests scheduling and attribution, not Morse decoding accuracy. CW alone cannot authorize an automatic reply.

SstvSessionService.CwId.cs:105–119,175–195,301 and SstvSessionService.Identity.cs:81–96 apply different continuity rules. Scope CW to the same uninterrupted capture as the image. When enabled for conflict checking, explicitly resolve or expire pending evidence before pausing RX. Preserve the configured FSK-only responder and ordinary CW delivery.

Two conservative or missing updates also merit regression tests. Duplicate in-window FSK or uninformative CW replaces the snapshot, which can disarm a pending reply by reference comparison. A worker finishing an older CW window after the next image locks cannot update that older manual inbox row. See Identity.cs:24–38,53–59,91, GuidedQsoPaneViewModel.Automatic.cs:92–96 and RxImagePaneViewModel.cs:2032–2035. These two observations are source-only.

### 5. Punctuation still bypasses first-answer validation

**Reproduced.** The first report accepted “(R) UR RSV {rsv}”, “(RRR) UR RSV {rsv}” and “RR73/ UR RSV {rsv}”. It rejected “UR RSV={rsv}” despite the report being correctly assigned. The latter is a usability finding. QsoCardLayout.cs:104–135 uses two different tokenizers. Use one punctuation-aware representation for acknowledgements, report role and required fields while preserving callsigns such as portable suffixes and the distinction between R and an echoed value.

## Remaining workflow and Help issues

- **Medium, reproduced.** The new binding protects freshly seeded libraries. An older German library with “Antwort + Bild” and a custom “Reply + picture” selected the custom card under Japanese. The UI test used the installed translation values in a test double. DefaultTemplateSeeder.cs:69–75,91–93 skips already handled keys. TxImageEditorPaneViewModel.Reply.cs:89–105 favors the alternate title. Preserve unambiguous original IDs on upgrade and ask the operator to choose when several candidates match. Never recreate deleted cards.
- **Medium, directly checked.** The Japanese and Chinese Tune steps are corrected. The workspace summaries in assets/help/ja/index.html:199 and assets/help/zh/index.html:199 still label Pwr as パープル and 转动. Use the displayed Pwr label and explain TX audio gain. Extend the label check beyond the Tune article.

## Verification and reproduction

The unmodified focused suites passed 184 Application, 303 Radio, 66 UI and 141 SSTV identification/CW cases. Ten platform-specific radio tests were skipped. These are 694 passing baseline cases. The new probes yielded 15 failing assertions and six passing controls or characterization cases. Several assertions cover the same root cause. The test-only [patch](regression-probes.patch) and [results](probe-results.txt) are adjacent to this report. No production files were changed.

The 11-language checks passed for 1,514 UI keys, both feedback forms and 34 Help topics per language. The 88d973b Windows ZIP passed SHA-256, CRC and comparison of 45 packaged JSON and HTML files with source. Ordinary wire format and the DSP core have no changes in this range. No real radio, on-air transmission, Windows launch or external receiver was used.

To repeat, use a throwaway checkout at 88d973bd with the repository's SDK and .NET 8 runtime. Apply the patch there. The failures are intentional reproductions of the current code. In an exported tree without Git metadata also pass -p:SourceRevisionId=88d973b to the build.

```sh
git apply /absolute/path/to/regression-probes.patch
dotnet test tests/ScanlineStudio.Application.Tests --filter 'FullyQualifiedName~Reaudit|DisplayName~audit-'
dotnet test tests/ScanlineStudio.Core.Radio.Tests --filter 'FullyQualifiedName~Reaudit'
dotnet test tests/ScanlineStudio.UI.Tests --filter 'FullyQualifiedName~Reaudit'
```
