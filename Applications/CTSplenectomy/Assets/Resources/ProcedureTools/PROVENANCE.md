# Reused internal operative tools

Copied without geometry changes from this repository. These instrument FBXs were authored by `UnityVetLabXR/Tools/blender/generate_hero_instrument_assets.py`; they are not claimed as third-party CC0 instruments. Preserve repository ownership and source provenance.

The separate SupportHand asset remains in ProcedureHands and is the CC0 MakeHuman derivative documented in `UnityVetLabXR/ExternalAssets/MakeHuman/ASSET_RECORD.md` (source body extraction, cropped wrist, reorientation, subdivision and glove material). This folder does not duplicate or modify that hand source. Runtime deformation is an educational grip visualization, not a validated anatomical or contact-mechanics model.

| Asset | Source path | SHA-256 |
|---|---|---|
| scalpel.fbx | `UnityVetLabXR/Assets/Resources/VetLabHighFidelity/Prefabs/Instruments/scalpel.fbx` | `f8dd3cec0675271281ca006dc45540d9e6999ce3bc00a9df1a6f26a734eee3da` |
| tissue_forceps.fbx | `UnityVetLabXR/Assets/Resources/VetLabHighFidelity/Prefabs/Instruments/tissue_forceps.fbx` | `150992c5334d0cf4041b1a9cbacebe21f9d34107c828b4754b294e3ccbc08aa0` |
| hemostat.fbx | `UnityVetLabXR/Assets/Resources/VetLabHighFidelity/Prefabs/Instruments/hemostat.fbx` | `26fcc6022819ff41b6ff7304d3cc33184ea73e7c297aed14a8c9a80ca69caaf5` |
| mayo_scissors.fbx | `UnityVetLabXR/Assets/Resources/VetLabHighFidelity/Prefabs/Instruments/mayo_scissors.fbx` | `f720c1d0708b086e912c77fe075eebb4a017be7c63d06183b1d6064ae96d9d24` |
| needle_driver.fbx | `UnityVetLabXR/Assets/Resources/VetLabHighFidelity/Prefabs/Instruments/needle_driver.fbx` | `a3303c2ad9bb268873c1c5c86f8e215d8c473b42879e2cfc89c1411dfe453640` |
| towel_clamp.fbx | `UnityVetLabXR/Assets/Resources/VetLabHighFidelity/Prefabs/Instruments/towel_clamp.fbx` (instrument-v2.4.0 manifest, Backhaus 0.13 m) | `4cb89ececb254e2ae80561f89a0fc6561cc759a5e0d3fb6a0bebdd0f5a1e114e` |

## Electrocautery pencil (new, 2026-11-26)

`electrocautery_pencil.fbx` is original geometry made for the surgery lecture B8 hemostasis step by `build_electrocautery_pencil()` in `UnityVetLabXR/Tools/blender/generate_hero_instrument_assets.py` (`blender -b --factory-startup -P <script> -- --asset=electrocautery_pencil --out=<this folder>`, Blender 5.2.2). It uses the scalpel's frame (tip at -Z, 0.155 m) so the hand reuses the scalpel pencil grip. It is a display model only, with no electrical behaviour. First version SHA-256 `857770d0301d32f65a4d196637567ba3f42722cbe526be1fd131b85d1ea48d80`.

Since 2026-12-29 it is made by `electrocautery_pencil()` in `UnityVetLabXR/tools/blender/generate_fine_instrument_tips.py` (`--only=electrocautery_pencil`): shell in two halves, ribbed rubber grip, two dished buttons in a dark rim with the cutting button nearer the tip, insulated electrode foot, round-ended flat electrode, cable boot. Own shape, not a maker's product; sizes and colours are display choices. Length, handle radius, cable and WorkingTip are unchanged. SHA-256 `b36a4fd06fbc80eb555054db2997dd47e8342268ca26a7189c5b23fab34293fb`.

## Vessel sealer (new, 2026-11-26)

`vessel_sealer.fbx` is original geometry for the optional stage 8 vessel sealer. It is made by `build_ring_instrument("vessel_sealer", 0.159, "vessel_sealer")` in the same generator (`--asset=vessel_sealer --out=<this folder>`). It has the hemostat's ring handles and length, so it reuses the hemostat ring grip and tip registry values, plus insulated jaws with steel electrodes, a housing and a cable. It is a display model only, with no electrical or seal model. SHA-256 `d3727508fc1676b248146c3cce6be669090534029648dffd7b7ceda915ad3eb0`.

## Finer working ends (2026-12-23)

Seven files in this folder replace the versions listed above. They are original geometry made by `UnityVetLabXR/tools/blender/generate_fine_instrument_tips.py` (`blender -b --factory-startup -P <script> -- --out=<this folder>`, Blender 5.2.2), which reuses the handles, rings, box lock and tip positions of the older generator. The copies in `UnityVetLabXR` stay as they were. Tooth pitch, groove depth and edge radii are display choices, not measurements of a product; nothing was copied from a product model.

| Asset | New working end | SHA-256 |
|---|---|---|
| hemostat.fbx | half-round tapered jaws, lengthwise grooves, cross teeth at the end, blunt round tip | `40e08eedc428866b7fbeb8b94964567a03ee2f527373f6fab7ec5409c383812a` |
| needle_driver.fbx | short half-round jaws closed on the needle, cross teeth | `c3e07b71e953d336f8b87da43c4a53f8af55144ab5a3da20c41a584799a4892a` |
| tissue_forceps.fbx | two thin flat spring arms joined at the rear, ridged where the fingers press, fine ends with interlocking teeth (the arms used to be thick rods 3 cm apart with loose teeth) | `d21a3e4283e4263c63d207637bcf226014df571295e43f838d5042ce0b078267` |
| mayo_scissors.fbx | blades with a ground bevel along the edge, a slightly hollow shear face and a rounded back, narrowing to a blunt Mayo tip | `6a6901c16ce894c251bbac5cc4cd59c5b262ef922417b2a6ed6fca24486212b0` |
| vessel_sealer.fbx | round-ended insulated jaws with a steel plate on each inner face | `6c2f5cac5d881db703f81d5aefe1c52902459178e05a107917e66f27c12a0253` |
| scalpel.fbx | No. 3 handle with crowned faces and a round butt; No. 10 blade with a straight back, curved belly and ground edge | `0cc3887beedce3c47b81c222bc5ddf3eefc3616ed5694e855b696af98e4517c5` |
| towel_clamp.fbx | the last sections of both tines drawn to a sharp point; the older file reopened, all other parts unchanged | `eb3f344681d2223ef26bafdba03cc08a63e6a2a35dcde2ace4dcef253d85b32f` |

## Hemostat lock and ratchet (2026-12-27)

`hemostat.fbx` is made again by the same script (`--only=hemostat`). The round joint is now a long flat box lock, the shanks run into it, and two toothed ratchet arms (`RatchetArm`) meet between the finger rings. The finger rings, the jaws, the overall length and the working tip are unchanged. The pattern follows the hemostat drawings in the surgery lecture's instrument lecture (24:36), used as a reference only: nothing was copied or traced, and the sizes are display choices. It replaces the hemostat in the table above. SHA-256 `03033ce2d848099b5f06ca511f213bde9fea3989c21c832b6eedc2707adb29d3`.

## Needle holder lock and ratchet (2026-12-27)

`needle_driver.fbx` is made again by the same script (`--only=needle_driver`) with the same lock and ratchet. The lock now sits 40 mm from the tip instead of in the middle, so the jaws are short, as in the Mayo-Hegar drawing of the same lecture (15:50; reference only, nothing copied or traced; the sizes are display choices). The finger rings, the overall length and the working tip are unchanged. SHA-256 `0b59cea94cdb70821ce617617d05616e1f3ab3bc98fac2243e90b9304e9285f5`.

## Closed finger rings and rounded ratchet arms (2026-12-27)

`hemostat.fbx` and `needle_driver.fbx` are made again by the same script (`--only=hemostat --only=needle_driver`). The finger rings are closed: they had a fine gap where the two ends of the bent tube met. The ratchet arms have round backs and only a narrow flat strip with the teeth, because flat ones threw the lamp back as white plates. Ring size and place, shanks, lock, jaws, length and working tip are unchanged. They replace both files above. SHA-256 `49182914971aaef4511c04ee90536c77bdcd49ecbe3e88d35269be36060fff96` (hemostat), `e6fbc7075c7a34dedf2f577809c0ebf1886d16106ada3bfc899991a163879cec` (needle holder).

## Box lock closed over the jaws (2026-12-28)

`hemostat.fbx` and `needle_driver.fbx` are made again by the same script (`--only=hemostat --only=needle_driver`). Seen from 25 cm the hemostat jaws broke through the face of the box lock as points, and the seams were straight rods that floated over it. The lock now stays thicker than the jaws right to its end, the bow of the hemostat jaws starts outside it (the last two thirds of the jaws are unchanged), the needle holder jaws are no wider than the lock at their root, and the seams are fine lines that follow the face. Rings, shanks, ratchet, outer size of the lock, length and working tip are unchanged. They replace both files above. SHA-256 `d494a09b78fcc92dc2786ab2443aee235b5b65a49efde78f282fb2eef04d2e2e` (hemostat), `158ebfb47806d97025be94f75e0865760cc33dabafbe72c7e17e59cf53da3d52` (needle holder). The end of the lock towards the shanks is rounded: as a flat plate it flashed white. The shanks end inside the finger rings instead of standing out of them as cut rods, and the flat strip of the ratchet arms is narrower (N449, N450).
 The seams of the box lock stand 0.08 mm out of it since 2026-12-29: with 0.03 mm the facets of the lock broke them into dots. They follow the outline of the lock right round it (N655); before, they stopped on its face and read as a scratch.

## The lock runs on into the shanks (2026-12-30)

`hemostat.fbx` and `needle_driver.fbx` are made again by the same script (`--only=hemostat --only=needle_driver`). Two round shanks stood in the end of a box. A new part on each side, `LockShoulder`, is flat with the lock at one end and round like the shank at the other (N919). The finger rings, `HandleShank`, `BoxLock`, jaws, length and working tip are unchanged, so the ring grip is fitted to the same parts. The sizes are display choices. SHA-256 `3d91a6f2e4c17519bf7758c5cae6cbd21c6beb56d96204951a1430ccc2c2c5ce` (hemostat), `6f1380b753f7ad04e5864079e90c3ec778872c02ded38d0bb687bbb716a4572c` (needle holder).

## Scalpel with grooved grip and slotted blade (2026-12-29)

`scalpel.fbx` is made again by `UnityVetLabXR/tools/blender/generate_fine_instrument_tips.py` (`--only=scalpel`). The handle was as broad as a brush and had no grooves. It is now slimmer, with cross grooves near the front, a stepped shoulder and a neck that carries the blade through a real slot. Pattern: the scalpel drawings in the surgery lecture's instrument lecture (6:00-9:36; reference only, nothing copied or traced; the sizes are display choices). Overall length, handle thickness under the fingers and the working tip are unchanged. SHA-256 `9f1946fb65ebaec271b7771898a6f5dee7ed7ebc46f709147293edd1c3918120`.

## Scissor joint and vessel sealer body (2026-12-29)

`mayo_scissors.fbx` and `vessel_sealer.fbx` are made again by the same script (`--only=mayo_scissors`, `--only=vessel_sealer`). The round joint with a ball-headed pin is now two flat halves that pass each other, held by a low slotted screw, and each shank runs into its half in one piece. The scissor blades are up to 1.2 mm wider. The sealer has a pale two-part shell with one oval button and three ribs, dark insulated jaws and a cable boot; it is an own shape and not the shape of one maker's product. Finger rings, shank positions, overall length and working tip are unchanged. The scissor joint follows the Mayo scissor drawing in the surgery lecture's instrument lecture (v07, 9:48-12:21), used as a reference only: nothing was copied or traced, and the sizes are display choices. They replace the two files in the table above. SHA-256 `9c5b3bf942a7faa4ce1af1953f75763e75900c21c18723923cb30f06956de90c` (scissors), `dba3f46c6634d857ba4318dc4d7b6d92784e3b29df30916c661014a62f369bb8` (sealer).
