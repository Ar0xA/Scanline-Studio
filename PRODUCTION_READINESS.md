# Scanline Studio production readiness

Started 30 December 2026 on the 0.9.6-beta development tree. Owner of each change records the test run and screenshots before marking it verified. The release decision belongs to the project maintainer.

## Localization review · 30 December 2026

The desktop and offline content in `e464cdc` cover 11 languages, each with 1,599 UI keys, 34 Help topics and two forms. Linux verification passed 2,452 distinct tests, including 147 rendered checks. Simulated language reviews identified corrections to radio controls, report direction and warnings. Fluent operator review and testing of native file dialogs on each platform remain open.

Illustrated reports linked under `docs/` are local review artifacts. The score history and sample CSV are included in the repository.

## Iterations 4 and 5 · 30 December 2026

[Illustrated desktop review](docs/operator-review-04.html) · [Score history](OPERATOR_SCORES.csv) · [Example standings](samples/contest-standings.csv)

**20/20 simulated operator goals passed, up from 17/20.** Two independent reviewers reassessed all 20 cases in iteration 4. The mean was 9.45. They repeated six after iteration 5. Using the latest result for each case gives a mean of 9.8 and a minimum of 9. The original achievement requirement and 7/10 threshold stayed in place. These are scenario results based on source, captured desktop sessions and test evidence. Field gates remain open.

| Previously open goal | Earlier | Iteration 4 | Iteration 5 | Verification |
|---|---:|---:|---:|---|
| 46 · Pin and recall a template | 5 | 8 | 9 | Library opens from an empty slot. Pin restores editor focus. The key on the library row works during a slow save. A second press is suppressed during that operation and typing in search never recalls. |
| 67 · Choose quality and robustness | 7, partial | 9 | — | The selector explains protection, airtime and image detail. A real OpenJPEG host estimate on one 11,925-byte image gave Robust 121.6 s, Normal 54.8 s and Fast 50 s. Raising the target produced 25,534 bytes and 98 s on Normal. The rendered UI uses simulated durations. No transmission or channel-quality measurement was made. |
| 100 · Follow rival scores and rates | 0 | 10 | — | A local file replacement changed PA1ABC from second with 150 points and 9 QSOs in the last hour to first with 250 and 24. A partial write retained the last valid table with a warning. |

**Receive** starts in Full. Simple view is optional and remembered. It keeps audio diagnosis, auto-detection, picture progress, callsign, reply, logging and stop controls. Tours temporarily reveal their targets. A view change leaves the plot preference, picture and ongoing reception intact. Simple view still allows transmission. Both layouts expose Export frame, which snapshots pixels before the file picker. Inactive audio-save and TX error indicators are hidden. The French large-text footer and German send details were rechecked.

**Follow-up** covered 21, 38, 46, 52, 82 and 91. The second pass clarified Enabled and direct USB or serial Hamlib, moved Use for reply next to its hint, displayed the recall key on pinned rows, pointed to the manual route from the simulation tour and made the required callsign label persistent. The latest 9s reflect keyboard traversal, scrolling to Pin, limited preview height and dismissing the Guided tour. Keep the manual review gate in place.

### Local logger contract

Open **Logbook → Contest standings → Open logger CSV…** and choose a local file. It is read only while the window is open. Manual refresh and a five-second timer share one reader. A two-minute timestamp difference triggers a warning. Closing the window stops polling. The logger computes points and trailing-hour QSOs. Rank is within this file only. Equal scores share a place, followed by the next occupied position. The callsign field can track a different entry without changing station settings.

Use UTF-8, the header `callsign,score,rate`, one unquoted row per station, non-negative whole numbers and a line ending after every row including the last. Callsigns are case-insensitive, up to 32 ASCII letters, digits, slashes or hyphens. Limits are 1 MiB and 10,000 rows. Write a temporary file and replace the selected path atomically. A valid prefix ending at a row boundary can look complete during an in-place rewrite. This viewer does not import contacts, calculate contest multipliers or implement the retired contest log. Compatibility with a particular logger export remains a field check.

**Verification** · Linux recorded 4,027 passing test results and zero failures across the final runs. Two existing imaging cases were skipped, the opt-in preview timing probe and CQ-BLIT-FAROUT. Coverage includes 973 Application, 2,255 UI, 333 Imaging, 268 Logbook, 26 Localization, 26 focused Host and 146 rendered cases. All 11 Help guides passed validation. Chromium checked all 32 report captures and four filters at desktop and mobile widths. Whitespace checks passed. The four new layout combinations were English and Japanese at normal size plus German and French at large size. Six neighboring workflows ran at both sizes in every language.

### Next work

1. Preserve these tasks as regression checks. Continue with the remaining release gates below and retest affected goals on the next change.
2. Check the selected logger's actual export and refresh cadence, physical keyboard and assistive navigation. Rehearse manual external-program replies with radio output disconnected.
3. Before release, repeat the full panel, complete the systemic audit at its prescribed gates and keep hardware, platform and supervised operator evidence separate from simulation scores.

## Review 03 · More varied operators and a simpler Receive view · 30 December 2026

[Compare layouts and filter the 24 walkthroughs](docs/operator-review-03.html) · [Individual findings](docs/operator-review-03.csv) · [Six repeated scores](OPERATOR_SCORES.csv)

This was a review and a temporary Avalonia prototype. The application remains unchanged. Eighteen additional roles included a teacher, club supervisor, screen-reader user, digital operator on a short display and a shift operator. Six original cases were independently reassessed. Across the 24 tasks, 10 were clear, 10 encountered friction, two were blocked and two need further verification. The new roles remain separate from the release panel. The latest panel result is **17/20**.

**Recommendation.** Offer an optional Simple view on Receive and keep Full as the initial view. In English at 1280 × 640 the picture measured 223 × 178, 387 × 310 after closing Spectrum & waterfall, and 421 × 337 with the trial layout. Hiding additional controls without reorganizing the screen gave no extra picture space. The direct export action and a clear way back to manual modes matter. A simplified display does not prevent transmission.

1. **Fix Pin and keyboard recall first (46, 6 → 5).** After a pointer click on Pin the test window had no focused control. Pressing 1 failed in all four configurations. With focus on Rotate the same key recalled slot 1. Show the assigned slot, give the editor appropriate focus and preserve number entry in text fields. Verify with a physical keyboard as well as automation. Unclip German labels.
2. Resolve the French large-text overlap between free space and the daily image count. Clarify inactive Saving audio and TX ERROR indicators. Make the plot toggle obvious and expose Export frame directly (26, 9). If implementing Simple, retain the input check, stop actions, warnings, progress, contact context and logging. Preserve the previous view, focus, pending edits and active contact. Verify keyboard traversal, native screen readers and simulated mid-decode and stop paths. Keep all Guided QSO checks intact.
3. Give HamDRM profile guidance beside the selector (67, 6 → 7, still partial). With a prepared card the estimate appeared and refreshed. The numbers came from a fake service. Verify the actual encode separately. Case 100 remains blocked by missing contest functionality. Cases 32 and 82 remain at 10.

The Linux review passed 248 distinct checks, including four temporary layout comparisons, 66 other rendered workflows and 178 focused UI tests. Screen-reader announcements and public-station transmit restrictions remain unverified. Use iteration 4 for the next ledger entries.

## Iteration 2 · Receiver input and keyboard access · 30 December 2026

[Illustrated review](docs/operator-review-02.html) · [Score history](OPERATOR_SCORES.csv)

**17 of 20 now pass, up from 13.** Two independent simulated reviewers reassessed six tasks. The other fourteen retain their earlier results. Five tasks with comparable scores averaged 7.0 before and 9.8 after. The sixth, keyboard navigation (20), moved from unverified to 9. All six achieved their goals.

Receive shows the opened input and links to Audio settings. The unfiltered peak helps distinguish silence from a zero RX reading after filtering. Settings show the selection and active device separately, give steps for missing inputs and warn if the selection is deferred, rejected, fails or opens another device. This is a sampled level check. It cannot confirm an SSTV signal, detect every stalled driver or identify a physical cable.

Feedback changed the design twice. A guest (01) wanted the retained picture identified and a beginner (04) wanted a clear result after Apply. Both now score 10. Auto-detect now reads Enabled or Paused independently of Listening (21). The recording task (26) fell from 10 to 9 because Save frame requires opening Picture actions. The silent receiver task (73) passed in the simulated input, fallback and filtering scenarios.

1. **Next iteration** address pinning templates for keyboard recall (46, 6/10). Check empty slots, Library, German large text, physical number keys and whether shortcuts interfere with typing. Recheck adjacent editor workflows and the discoverability of saving a received picture (26).
2. Verify a prepared HamDRM image, size and timing estimates and explain the robustness tradeoff (67, 6/10). Keep the live contest goal (100, 0/10) open pending rules and a legitimate standings source. Work on testable local rate and duplicate behavior with case 99.
3. Keep the remaining step 6 accessibility and first-use checks, steps 7–11 and field gates open. Test similarly named audio devices, fixed-output radios and real disconnection or reconnection with an operator. Check the keyboard path on native platforms.

Verification on Linux passed 2,672 distinct tests. These included 2,250 UI, 307 session, 66 rendered workflow, 26 localization and 23 bundled Help tests. The three rendered workflows each ran in all 11 languages at normal and large text. The keyboard route passed for single-row and wrapped tabs. The independent audit identified fallback and stale decoder lock after Stop, both covered by the final tests.

## Iteration 1 · 30 December 2026

[Illustrated review](docs/operator-review-01.html) · [Scores and follow-up tasks](OPERATOR_SCORES.csv)

Implemented the first five fixes. Manual SSTV and HamDRM block empty cards and offer photo or text actions. This checks card content, so an imported image with blank pixels can still pass. Recording requires live capture. ADIF export offers all contacts or current matches and reports the count written. Save and Update stay visible in a short logbook window. Gallery explains empty results and offers a reset.

Independent simulated feedback led to two further changes. Clarifying “Abort picture” and disabling it when idle brought case 21 from 5 to 6 to 9. Marking the required callsign brought case 91 from 6 to 9 to 10. Across the seven panel tasks with comparable before and after evidence, the mean rose from **5.3 to 9.7**. Other tasks establish a baseline for later comparisons.

**13 of 20 passed, six remain open and one needs more evidence.** Six additional regression scenarios are tracked separately. Keep the following order unless new evidence changes the risk.

1. Start step 6 with receiver input selection, proof of listening and recovery from silent audio (04, 01, 73). A guest scored 7 but could only partially confirm reception. Verify keyboard access to the wrapped Forwarding tab (20) while testing setup.
2. Resolve rack pinning at large text in German (46) and verify HamDRM estimates with a prepared card (67).
3. Keep competition scoring and standings (100) open until rules and a trustworthy data source are established. Recheck duplicate warnings (99) and older contact selection against a populated database (94). Continue through the remaining delivery steps and field gates.

Verification on Linux passed 2,463 distinct tests across UI, rendered workflows, logbook service and storage, localization and bundled Help. The priority actions were exercised in 11 languages at two text sizes. No live radio or human operator testing took place.

## Definition of done

1. Close all five priority findings with regression tests and an independent review. An unresolved risk of inadvertent transmission, silent data loss, or incorrect contact attribution blocks release regardless of the usability score.
2. Use the representative 20-profile panel below from the [100 desktop scenarios](docs/application-field-study.csv) and [baseline study](docs/application-field-study.html). Keep the original roles, goals and starting conditions. Every panel scenario must individually score at least **7/10** with its goal achieved. A blocked or unverified goal stays open. Do not substitute averages or drop difficult tasks.
3. Pass the technical, accessibility and field gates below on the actual release candidate. Simulated operators can assess workflow. They cannot certify hardware behavior or replace human usability testing.

## Measurement protocol

The original 35 clear, 51 friction, 4 blocked and 10 unknown decisions are categorical. Do not convert them into scores. Rescore the old and new interfaces from the evidence, using the same goal and rubric. Have a reviewer who did not implement the change assess both. Record the path, evidence, scores, remaining issues and proposed fix by case number. Use independently ordered comparisons where possible.

| Dimension | 0 | 1 | 2 |
|---|---|---|---|
| Find the action | Cannot find it | Needs a hint or detour | Obvious in the task context |
| Understand it | Misleading | Some ambiguity | Action and scope are clear |
| Achieve the goal | Fails | Workaround or partial | Correct result verified |
| Feedback and recovery | No useful feedback or unsafe | Incomplete guidance | Clear state and safe way forward |
| Effort and access | Inaccessible | Avoidable scrolling, typing or guessing | Direct and legible at the tested size |

Use **unknown** for insufficient evidence instead of guessing. Sum only complete assessments. Require 2 for goal achievement and no unresolved critical risk even if the total reaches 7. Repeat any lower-scoring or unverified route after fixing it. For each pass run a neighboring task to detect regressions. Use visual and keyboard checks at normal and large text. Preserve screenshots and a separate score ledger. Re-run all 20 before release. Keep the remaining 80 available for targeted regression checks.

## Representative review loop

The [score ledger](OPERATOR_SCORES.csv) fixes two profiles per area. Cases 01, 04, 11, 20, 21, 26, 32, 38, 41, 46, 52, 60, 61, 67, 73, 79, 82, 86, 91 and 100 include visitors, accessibility needs, editors, station managers, manual partners, digital users and competition. Additional regression rows cover linked tasks such as export. Report their scores separately.

1. Choose the most consequential open risk, then the lowest verified scores. Implement a focused change and test it with simulated services.
2. **After every iteration** gather fresh independent feedback on affected panel members and adjacent tasks. Compare the same roles and goals against the previous version. Retain the original evidence and append new ledger rows, including unknowns.
3. Record what worked, what got worse and how the evidence changes the next priority. Reopen regressions. Recheck all 20 at broad milestones. Never carry forward an old score as a new assessment.
4. Continue the hourly local loop while actionable work remains. Stop on completion or pause with the precise remaining external requirements when no independent work remains.

Append a row per reassessed case using the original group, role and task. Increment the iteration number. Enter the five dimensions in table order separated by spaces and their sum in the score column. Leave unsupported scores blank and explain the missing evidence. Count only the latest result per panel case when reporting progress.

## Delivery sequence

| Step | Scope and cases | Implementation and acceptance |
|---|---|---|
| 1 | Prevent accidental empty sends · 41, 61, 70 | Guard manual SSTV and HamDRM send on a fresh or cleared canvas. Explain how to start. Exercise photo, text-only, undo, removal, mode switch and Stop TX with simulated services. Keep intentional calibration separate. |
| 2 | Capture and recording · 01, 21, 26, 73 | Distinguish auto-detection from listening. Prevent the WAV picker when capture is off, recheck after the picker, preserve Stop recording and point to Start RX. Check stop, restart, pause and failure paths. |
| 3 | ADIF scope · 94, 96 | Make all records and current matches explicit in Tools and Logbook. Use the same query throughout each export. Verify old and recent contacts, edited filters, cancellation and errors. Keep the current search and draft intact. |
| 4 | Small-window logging · 36, 91–93 | Keep Save and Update in view at 1280 × 640. Preserve the duplicate warning, edit, discard and keyboard paths. Give both report directions permanent labels in the link dialog. |
| 5 | Gallery recovery · 31, 32, 38, 40 | Distinguish a genuinely empty archive, an empty day, loading and zero matches. Include a way back to results and explain reply replacement. Keep the large-history display cap and selection behavior. |
| 6 | First visit, options and accessibility · 01–20, 71–80 | Give visitors Listen only, station setup and practice routes. Show the selected device and input state. Explain setup exit, local Apply actions and disabled settings. Verify contrast, keyboard focus, language switching, guide searches, configuration recovery and scaled desktops. |
| 7 | Receive and editor · 21–50 | Put image actions beside the image and audio actions near capture. Make spectrum collapse, trace, template import, layers, styling, undo scope, rack keys and pending reply actions discoverable. Test gallery delete recovery, archive search and large libraries on disk. |
| 8 | Station and send setup · 51–70 | Explain direct, network and manual connections. Separate tests that key a radio. Name frequency shortcuts and power units. Surface HamDRM, ID choices, progress and individual readiness failures. Retain the global stop action. |
| 9 | Guided exchanges · 81–90 | Show elapsed waiting and next steps. Rehearse complete or partial FSK-ID, both OCR engines, disagreement, noise, wrong partner, no data, manual peers, silence and PTT recovery. Ask only for uncertain fields. Require explicit proof of correct partner, reports and a single draft. |
| 10 | Archive and competition · 91–100 | Preview overlapping ADIF imports, distinguish QRZ lookup and upload, verify forwarding. Test duplicates and keep the external-logger standings and trailing-hour count checks. Validate the CSV contract with the selected logger. |
| 11 | Full review and release | Repeat all 20 panel tasks, independently audit the combined changes and resolve every failure. Record remaining production gates separately from simulation results. |

## Technical and field gates

- Run focused tests after each change. Broaden to the solution, locale and offline help checks, rendered workflows at both text sizes in all supported languages, and platform-specific packaging and install/upgrade/rollback checks. Verify backups with disposable data and restore from an earlier version. Review dependency advisories including the existing ImageSharp warnings.
- Test Windows, Linux and macOS with real keyboard navigation, screen readers and representative display scaling. Measure startup, large archives and long sessions. Check disconnected devices, device changes, missing credentials and backend failures.
- Use the repository [audit playbook](docs/audit-playbook.md) at the release milestone with its prescribed gates. Verify the composed TX, RX and CAT paths, golden vectors, PTT release, SWR and recovery on supported equipment. Resolve the [Guided QSO release limitations](RELEASE_NOTES.md), including delayed CW-ID, before recommending live use. Keep Guided testing disconnected meanwhile.
- Conduct supervised sessions with first-time listeners, operators using other software and contest users. Record task completion, wrong turns, interventions and recovery. Confirm behavior on actual equipment under controlled conditions and publish known limitations. Keep release blocked until all required evidence is available.
