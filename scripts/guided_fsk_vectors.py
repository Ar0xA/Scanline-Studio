"""Generate offline Guided FSK v2 vectors independently of Scanline's C# codec.

Run without arguments for the ten test cases, or pass --wav NEW_DIRECTORY
for five independent 48 kHz mono PCM tails. No network, radio or playback.
"""

import argparse
import logging
import math
from pathlib import Path
import struct
import wave

A, B = "PA1ABC", "DL2XYZ"


def vector(step, sender, peer, report=0, echo=0, version=2):
    header = 0x977
    count = 12
    fields = [(version, 3), (step, 3), (0x23456, 18), (len(sender), 5), (len(peer), 5)]
    fields.extend((ord(char) - 32, 6) for char in sender + peer)
    fields.extend([(report, 8), (echo, 8)])
    for value, width in fields:
        header = (header << width) | value
        count += width

    # Polynomial long division with an initial register of 0xffff.
    remainder = (header ^ (0xFFFF << (count - 16))) << 16
    while remainder.bit_length() >= 17:
        remainder ^= 0x11021 << (remainder.bit_length() - 17)
    logical_bits = count + 16
    padded = ((header << 16) | remainder) << (-logical_bits % 8)
    packet = padded.to_bytes((logical_bits + 7) // 8, "big")
    return logical_bits, packet


def write_wave(path, bits, packet):
    # At exactly 48 kHz each chip has 480 samples and 15 or 17 complete
    # cycles. Reuse two tables with the same arbitrary initial phase.
    rate = 48000
    tones = [b"".join(struct.pack("<h", int(0.65 * 32768 * math.sin(
        0.53 + math.tau * cycle * i / 480))) for i in range(480))
        for cycle in (15, 17)]
    gap = bytes(2 * (rate // 5))
    data = bytearray(gap)
    for i in range(bits):
        bit = (packet[i // 8] >> (7 - i % 8)) & 1
        data.extend(tones[bit])
        data.extend(tones[1 - bit])
    data.extend(gap)
    logging.info("Writing %s", path)
    with wave.open(str(path), "wb") as stream:
        stream.setparams((1, 2, rate, 0, "NONE", "not compressed"))
        stream.writeframes(data)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--wav", type=Path, help="new directory for five valid WAVs")
    args = parser.parse_args()
    logging.basicConfig(level=logging.INFO)
    if args.wav:
        args.wav.mkdir(parents=True, exist_ok=False)
    valid = [
        vector(0, A, ""),
        vector(1, B, A, 214),
        vector(2, A, B, 220, 214),
        vector(3, B, A, 0, 220),
        vector(4, A, B),
    ]
    # Negative cases with a correct CRC.
    invalid = [
        vector(1, B, A, 226),
        vector(2, A, B, 220, 0),
        vector(0, A, B),
        vector(0, A, "", version=1),
        vector(1, B, B, 214),
    ]
    for index, (length, data) in enumerate(valid + invalid):
        print(length, "[" + ", ".join(f"0x{byte:02X}" for byte in data) + "]")
        if args.wav and index < len(valid):
            write_wave(args.wav / f"{index + 1}-tail.wav", length, data)
