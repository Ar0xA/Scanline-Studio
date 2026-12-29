# Guided FSK v2 reference files

This is an offline interoperability experiment. Disconnect test audio from transmitters. The
desktop program still sends ordinary FSK-ID. Both callsigns in the examples are test data.

Read the [wire format](../../assets/help/index.html#guided-fsk) for field order, report
encoding, CRC, audio timing, the five hex examples and receiver rejection rules. See the
[compatibility report](../../sstv-qso-assistant.md#reproduce-the-compatibility-checks) for
limits of the receiver tests.

Run from the checkout with the .NET 10 SDK, .NET 8 runtime and Python 3.

```sh
dotnet run --project tools/ScanlineStudio.GuidedFsk -- samples ./lab
python3 scripts/guided_fsk_vectors.py --wav ./vectors
dotnet run --project tools/ScanlineStudio.GuidedFsk -- read ./vectors/2-tail.wav
```

The Python output directory must be new. Its second file should decode as a report of
574 from DL2XYZ to PA1ABC, token 144470, 150 bits. Its hexadecimal bytes should match
`97746345631A4B12E39EB08518628F5800FE4C`. The two low padding bits are never sent.

The sample tool creates a new subdirectory containing three WAVs per turn. File numbers
1–5 correspond to step codes 0–4. Compare the standard Robot 36 file with the combined
file on the same receiver. Both should yield one full picture and the same ordinary ID.
The tail alone is for testing an independent decoder. It has no ordinary callsign packet.
To test timing, compare a combined file against a control padded with equally long silence
before the next picture. Record receiver name, version, mode, IDs, unexpected detections
and acquisition of the next frame. An unsupported standard file gives no compatibility result.

The reader checks the last 30 seconds of a 16-bit mono PCM WAV (8–96 kHz, up to 64 MiB).
It prints an observation without verifying a contact. Exit status 0 means success, 1 means
no unique valid packet, and 2 means an input or program error.
