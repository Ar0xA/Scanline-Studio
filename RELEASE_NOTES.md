# Scanline Studio 0.9.6-beta

**Draft for testing.** Please use **Guided QSO** in simulation with the radio disconnected for now. Live transmission still needs hardware testing. A CW-ID that arrives late or across an audio gap can be missed or associated with the wrong picture.

## Try a complete SSTV contact

Open **Guided QSO** between Gallery and Logbook. Choose **Simulate QSO · Call CQ** or **Simulate QSO · Answer CQ**. Scanline plays the other station with sample pictures. You can follow the exchange from CQ through the signal reports and 73 without transmitting or adding a log entry.

Choose **Set Guided QSO templates** to preview the five pictures. Use the built-in cards or your own layouts. Scanline fills in callsigns and reports and checks all five cards when you save. Pick one background per card or let Scanline choose at random from a selection of photos.

## What live mode does

- **Manual TX** lets you review each picture before sending. Replies default to FSK-ID. CW-ID is also available for manual replies when enabled.
- **Automatic TX** covers one attended contact. It displays your configured RSV before you start. Check the sender and picture, enter the report you received and confirm the exchange. Starting an automatic CQ or confirming a reply queues a real transmission without another approval.
- **Automatic channel checks** require live reception, automatic mode detection and CAT with a working S-meter. Scanline waits for five continuous quiet seconds. Decoded FSK activity and lost audio restart the timer. A quiet reading can miss weak signals. If you hear traffic, choose **Cancel automatic TX** while waiting or **Stop TX** while transmitting.
- **PTT recovery** blocks further sends, history replay, Tune and PTT tests if Scanline cannot confirm that Guided TX stopped. Check the radio immediately. **Retry PTT OFF** requests release on the original connection without resending the picture. If the connection is gone, verify on the radio that transmission has stopped before restarting Scanline.

Ordinary FSK-ID still carries the callsign. Read the report from the picture. The experimental extended FSK format documented in Help is for offline WAV tests only.

## Setup, tours and languages

- Open **Help → Station setup wizard** for audio, station details, radio control and identification.
- Receive offers a walkthrough after the welcome notice. Replay any of 19 tours from **Options → General → Guided tours** or use **Help → Tour this tab**.
- The interface, Help and feedback forms now support 11 languages. Brazilian Portuguese, French, Indonesian, Italian, Japanese, Polish, Russian, Simplified Chinese and Spanish join English and German.
- Scanline now remembers window size and position by default. On native Wayland, it restores size and maximized state only. Existing opt-outs are preserved.

## What to check in this beta

Preview your cards before use, especially if you have custom templates with the same names as starter cards. Some punctuation around report labels and acknowledgements can confuse the template checks. Please include the step, language and SSTV mode when reporting a problem through **Help → Report a bug**.
