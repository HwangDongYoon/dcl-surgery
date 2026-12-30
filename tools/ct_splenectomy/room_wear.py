"""Wear texture of the operating room (DCL/RoomSurface): seeded noise only, no photograph.
Run: blender -b --factory-startup -P tools/ct_splenectomy/room_wear.py   (Blender only for its numpy)
Channels, all with mean 0.5 and seamless at the borders: R broad stains with a few scuffs, G fine flecks, B and A slope of an uneven surface.
"""
import os, struct, uuid, zlib
import numpy as np

N = 512
OUT = os.path.join(os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__)))), "Applications/CTSplenectomy/Assets/Surgery/EnvironmentAssets/Resources/ExistingScene/Textures/RoomWear.png")
rng = np.random.default_rng(20261227); f = np.fft.fftfreq(N) * N; k = np.hypot(*np.meshgrid(f, f)); k[0, 0] = 1


def noise(low, high, slope):
    """Tileable noise with waves from low to high per tile; the amplitude falls with the power slope."""
    n = np.fft.ifft2(np.fft.fft2(rng.standard_normal((N, N))) * k ** -slope * np.exp(-(k / high) ** 2) * (1 - np.exp(-(k / low) ** 2))).real; n -= n.mean(); return n / n.std()


def unit(a, spread): return np.clip(.5 + spread * a, 0, 1)


stain = noise(1.5, 90, 1.35); scuff = np.zeros((N, N))
for _ in range(46):  # short curved scuffs, wrapped round the borders
    p = rng.random(2) * N; a = rng.random() * np.pi; bend = rng.normal(0, .012); s = rng.choice((-1, 1)) * rng.uniform(.5, 1.6)
    for t in range(int(rng.uniform(14, 80))): a += bend; p += (np.cos(a), np.sin(a)); scuff[int(p[0]) % N, int(p[1]) % N] = s
scuff = np.fft.ifft2(np.fft.fft2(scuff) * np.exp(-(k / 190) ** 2)).real
fleck = noise(40, 170, .2); fleck = np.sign(fleck) * np.maximum(np.abs(fleck) - .9, 0) + .25 * fleck; fleck /= fleck.std()
height = noise(5, 60, 1.6); dx = np.roll(height, -1, 1) - np.roll(height, 1, 1); dy = np.roll(height, -1, 0) - np.roll(height, 1, 0); s = max(dx.std(), dy.std())
out = np.stack([unit(stain + scuff, .16), unit(fleck, .16), unit(dx / s, .16), unit(dy / s, .16)], -1); rgba = (out * 255 + .5).astype(np.uint8)
def chunk(tag, data): return struct.pack(">I", len(data)) + tag + data + struct.pack(">I", zlib.crc32(tag + data))
open(OUT, "wb").write(b"\x89PNG\r\n\x1a\n" + chunk(b"IHDR", struct.pack(">IIBBBBB", N, N, 8, 6, 0, 0, 0)) + chunk(b"IDAT", zlib.compress(b"".join(b"\0" + r.tobytes() for r in rgba), 9)) + chunk(b"IEND", b""))
assert abs(rgba.mean() / 255 - .5) < .01, "the texture may not change the mean tone of a surface"
print("WEAR", [round(float(c.mean()) / 255, 3) for c in np.moveaxis(rgba, -1, 0)], os.path.getsize(OUT), uuid.uuid5(uuid.NAMESPACE_URL, "dcl/room/RoomWear.png").hex)
