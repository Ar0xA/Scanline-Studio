"""Reproduce the offline GuidedFskExperimentTests vectors. No on-air allocation.

Use an integer for the complete logical packet and polynomial long division
for its error check, independently of the C# bit-reader and shift register.
"""

A, B = "PA1ABC", "DL2XYZ"


def vector(step, sender, peer, report=0, echo=0, version=1):
    header = 0xD53
    count = 12
    fields = [(version, 3), (step, 3), (0x23456, 18), (len(sender), 5), (len(peer), 5)]
    fields.extend((ord(char) - 32, 6) for char in sender + peer)
    fields.extend([(report, 8), (echo, 8)])
    for value, width in fields:
        header = (header << width) | value
        count += width

    remainder = (header ^ (0xFFFF << (count - 16))) << 16
    while remainder.bit_length() >= 17:
        remainder ^= 0x11021 << (remainder.bit_length() - 17)
    logical_bits = count + 16
    padded = ((header << 16) | remainder) << (-logical_bits % 8)
    packet = padded.to_bytes((logical_bits + 7) // 8, "big")
    print(logical_bits, "[" + ", ".join(f"0x{byte:02X}" for byte in packet) + "]")


if __name__ == "__main__":
    vector(0, A, "")
    vector(1, B, A, 214)
    vector(2, A, B, 220, 214)
    vector(3, B, A, 0, 220)
    vector(4, A, B)
    # Negative cases with a correct CRC.
    vector(1, B, A, 226)
    vector(2, A, B, 220, 0)
    vector(0, A, B)
    vector(0, A, "", version=2)
    vector(1, B, B, 214)
