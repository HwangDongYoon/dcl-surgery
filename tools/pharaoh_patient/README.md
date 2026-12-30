# Pharaoh Hound patient exterior (issue #178)

These scripts rebuild the selectable Pharaoh Hound patient in `Applications/CTSplenectomy/Assets/Resources/PatientVisualsPharaoh/`.
The work is original and parameterised Blender work. No generative 3D tools were used.

## Inputs

- Base skin, skeleton and skinning weights: the musculoskeletal-dog repository, MIT licence (Vittorio La Barbera 2025, commit 2e87897e).
  Set `DOG_ROOT` to the `musculoskeletal_dog/` folder of a checkout. The default is `~/dcl-iso/musculoskeletal-dog/musculoskeletal_dog/`.
- **Rights caveat (open):** that repository derives from the DeepMind dm_control dog model. The dm_control repository is Apache-2.0 (its LICENSE file, read 2026-12-28); no separate licence for the dog files was found there. The notices ship in `Assets/StreamingAssets/THIRD_PARTY_NOTICES.txt`. Have the rights checked before any sale build.
- Breed shape: `shape_s61.json` (`shape.py`; `shape_s60.json` plus the prepuce) targets FCI-St. N° 248, Pharaoh Hound. The committed body is `shape_s64.json`: withers about 0.56 m (FCI males 56-63.5 cm), see Body size below. Every entry has a `_src` note. Most entries are visual assumptions judged on blind-ranked renders.
- Ears (2026-12-21, #212 item 4): `shape_s63.json` is `shape_s62.json` plus `ear_drop`. In the tied dorsal pose the erect pinnae pointed straight at the table and read as horns through the positioner, so each pinna turns 60 deg outward and lies beside the head. The turn is blended over 0.06 m from the base; 0.02 m folded the root (#287 Mac verify). `hair_c219.json` is `hair_c218.json` plus `ground_sink_m` -0.0055154 m. The old ear tips were the pose's lowest point, and this keeps every non-ear vertex at its s62 position, so the CT fit, the spleen bed cache and `ties.json` stay as they were.
- Body size (2026-12-22): `shape_s64.json` is `shape_s63.json` plus `body_fit`, applied by `body_fit.py`. The user found the patient too large. The s63 body stood 57.8 cm at the withers, inside the breed standard, but its chest was wider and deeper than those of measured podenco relatives, and it held 25.9 L standing and 30.8 L in the tied pose. The declared weight is 22.5 kg: FCI gives none, AKC gives 20.4-24.9 kg, and `fit_ct.py` already used the middle of 20-25 kg. At about 1.0 L/kg (declared, 0.99-1.08) that is 22.5 L (22.3-24.3).
  - `scale` 0.97 on the whole body; chest width x 0.90; chest depth x 0.93 cranial to the xiphoid only, so the skin over the cut keeps its height.
  - `anchor`: the ventral chest skin follows the trunk instead of the raised forelimbs. `pull`: an inward offset at the shoulder and groin, where linear blend skinning swells the posed body. Each pose uses only the share it needs to stay within `swell_ratio` 1.04 of the standing volume.
  - Result: 22.4 L standing, 23.3 L tied, 23.1 L relaxed dorsal, 22.2 L lateral. Chest behind the elbow, measured on the tied mesh: width 17.4 to 15.2 cm, depth 27.6 to 25.3 cm, girth 72-75 to 65-66 cm.
  - Shapes without `body_fit` (the golden) are unchanged.
- Texture holes (2026-12-22): `export_unity.fill_unbaked` gives texels that the bake left at 0 the colour of the nearest baked ones. Skin triangles smaller than a texel could miss every texel centre and read as black slits where another pose stretched that skin.
- Coat: `hair_c218.json` (strand layout) and `coat_c17.json` (colours). These are visual assumptions, judged on renders. `hair_c218` is `hair_c217` plus `ventral_sparse` (2026-12-16, #225 item 3): a thinner coat and a lighter pink-tan skin base on the ventral trunk, axilla, groin and inner thigh.
- Pose: `surg_p7.json` is the tied dorsal recumbency for ventral midline celiotomy. Its `_src` field records each search round.
- Tail and paws (2026-12-21, #212 items 3 and 8, user decision "Both"): `surg_p8.json` is `surg_p7.json` with the tail curved sideways over its middle (`Ca_2..20_bend` 0, -2, -4, -6, -7, -7, -6, -4, -3, -2 deg) so it no longer runs straight past the table end. `hair_c220.json` is `hair_c219.json` with `white_toes: false` (tan paws) and `ground_sink_m` -0.0005971: the curved tail is the new lowest point, 4.918 mm lower than the old one, so the sink is cut by that much to keep the trunk and the tie points where they were (`ties.json` is byte-identical). Flexing the tied hind limbs was tried (hip 25, stifle -20..-60, tarsus -20..-40) and dropped: the folded limbs crossed the curved tail. The caudal drape was lengthened instead (`drape.central_half_z`).
- Hind legs (2026-12-22, #298 Mac verify): `surg_p9.json` is `surg_p8.json` with the tied hind legs abducted 40 deg (was 25) and the tarsus at 20 deg (its range maximum). The p8 tail tip lay up to 13.6 mm inside the left hind leg, and the paws stood 0.18 m above the table, so the drape tented over them and the toe pads showed through. Splaying the legs leaves the curved tail between them and drops the paw top to 0.12 m, with the lowest paw point 6 mm above the table; the trunk moves under 0.6 mm, so `ground_sink_m` and the CT fit are unchanged.

## Rebuild

```bash
cd tools/pharaoh_patient
EXPORT=out/p9 EXPORT_TEX=4096 SHAPE_JSON=shape_s64.json HAIR_JSON=hair_c220.json COL_JSON=coat_c17.json \
  blender -b --python real.py -- surg_p9.json out/unused 16 300000
FIT_XIPHOID_Z_M=0.0126 blender -b --python fit_ct.py -- out/p9 ../../Applications/CTSplenectomy/Assets/Resources/CT out/p9/fit.json
python3 ../ct_splenectomy/pharaoh_profile_inputs.py out/p9/fit.json
```

Copy `skin.bytes`, `eyes.bytes`, `fibres.bytes`, `skin_albedo.png`, `eye_albedo.png`, `ties.json` and `export.json` from `out/p9` into `PatientVisualsPharaoh/`.
With `TIES_ONLY=1` the export writes only `ties.json` (limb tie anchors) and stops before baking.
Without `EXPORT`, `real.py` renders Cycles stills of the pose's `shots` instead.

`export_p7.json` and `fit_p7.json` are the records of the first p7 export (shape_s61, hair_c217); the committed assets are now shape_s64 with hair_c220, recorded in `PatientVisualsPharaoh/export.json`: counts, bounds, hashes and the fit result.

## CT fit (fit_ct.py)

- Organs draw only inside the access window (CapsuleSurface `_InSitu`), and the anatomy view hides the exterior. So the fit sets what is seen, not a whole-body containment.
- Scale: CT liver 264.1 cm³ (joint-partition export) to the liver of a 22.5 kg dog (declared: 20-25 kg breed range, liver 3% of body weight, 1.05 g/cm³). Placement: the incision's cranial end lands on the xiphoid (Fossum). Lift: the highest organ point under the elliptical window sits 1 cm (declared body wall) under the ventral skin.
- Result for p7: scale 1.345, lift -0.010 m, liver about 643 cm³, organ floor 0.072 m above the table. Outside the window the organ block may cross the unseen flank of the narrow trunk.
- Body size change (2026-12-22): the CT scale stays 1.345, because it follows the 22.5 kg liver and not the skin. The slimmer flanks fall away faster beside the window, so the organ block went down 16 mm (lift 0.025 to 0.009 m in the profile's `ct.fit.pharaoh_*` rationale). `-surgeryCavityProbe`: shallowest organ 19.3 mm under the skin (18.9 mm before), smallest organ clearance within 5 cm of the midline 3.5 mm (6.7 mm before), at the edge of that strip. Further out the organ block crosses the flank skin in both bodies: 2.3 % of the organ points within 16 cm of the midline lie outside the skin (3.1 % before), from |x| 5.1 cm outward. The operative view draws organs only inside the window, so this is not seen there.
- **Limitation:** organ sizes come from a smaller dog and are not calibrated to this breed. `clinicalValidation=false`.

## Limb ties

`ties.json` holds the four table-tie anchors that `LimbTies.cs` draws for this patient. Each sits just proximal to the carpus or tarsus, where the skin's dominant bone changes from forearm/shank to paw. The band and axis rings follow `LimbPoseSolver`'s tie rule (0.015-0.025 m and 0.05-0.06 m proximal to the joint). The ring is not round, so the centre is the middle of its extent and the radius keeps 95% of the ring skin inside the band (declared assumption).

## Sex

The source CT does not record sex. The case is a neutered male. `shape_s61.json` adds the prepuce (`shape.add_prepuce`) on the ventral midline caudal to the incision (user decision 2026-12-07), so the incision, closure and CT fit stay unchanged. A real orifice lies nearer the umbilicus; this placement is a teaching compromise. Since 2026-12-11 (issue #196, compared with photo proportions) the sheath is a tube: round top, short vertical sides, a small fillet into the body wall, a round cranial cap with the orifice at its most cranial point, and a caudal fade into the belly. The tied pose stretches this skin about 1.6 times sideways, so the rest section is taller than wide; the rest top is 2.5 cm high with a 6 mm fillet into the body wall, so the posed side is not left in its own shade. Its length (0.085 m in rest space) stops before the pubic brim, where a longer sheath folds the posed skin into black speckles and a dark crease. `real.py` leaves the cap without coat strands (`bare_cap`). Sizes are declared assumptions; the `prepuce` block in `shape_s61.json` records each choice. After a geometry change, re-record the Pharaoh drape entries with `-surgeryPatientPharaoh -surgeryWriteDrapeCache <file>`, seeded with the default-patient entries.

## Ultrasound guide poses (#214)

`us_dorsal_relaxed.json` (untied, limbs folded and falling outward) and `us_lateral.json` (limbs flexed: scapula 20, elbow -95, carpus -50, hip -30, stifle -50, tarsus -30, so the paws stay over the table at 0.474 m across; it was 0.629 m with limbs near standing, ultrasound guide note 2026-12-14) keep the trunk, neck and tail of `surg_p7.json`. The lateral pose stays in the dorsal frame, because `SurgeryWorld.Ultrasound` turns the whole patient onto the side the user picks. Export each one with the same `real.py` EXPORT command as the tied pose. Then run `blender -b --python remap_pose.py -- <tied skin.bytes> <posed skin.bytes> <out>` so that the posed skin keeps the tied vertex layout and UVs. Copy the remapped `skin.bytes` and the export's `fibres.bytes` to `Resources/PatientVisualsPharaoh/Poses/<name>/`. After every tied-pose shape change, remap both poses onto the new tied layout: the tied export's vertex layout changes with it, and a pose on the old layout is rejected at runtime (`DCL_US Pharaoh pose export does not match the tied export`). Both exports triangulate the same mesh, so a committed pose skin can be remapped directly. Since #287 the poses keep the s62 erect ears this way (committed positions and `fibres.bytes` unchanged). The laid-out s63 ear became the lowest point in the lateral pose and lifted the whole patient 2.4 cm (`DCL_US ... lift` 0.043 to 0.067).

## Golden retriever (issue #125)

The golden patient is built with this same pipeline and replaces the V59 mesh (generative, forbidden by AGENTS.md). Inputs until 2026-12-23: `shape_g8.json`, `hair_g5u.json` and `coat_g4.json` (golden real-time grade; skin gain 1.0 so the under-coat skin stays coat-toned) for the Unity export (short surgical coat without belly feathering; standing renders use `hair_g5.json`), and the tied pose. Records: `export_g8.json`, `fit_g8.json`.

```
SHAPE_JSON=shape_g8.json HAIR_JSON=hair_g5u.json COL_JSON=coat_g4.json EXPORT=<dir> EXPORT_TEX=4096 blender -b --python real.py -- <pose.json> <outdir> 96 300000
blender -b --python sag.py -- <dir>   # surgery pose only: rests the lumbar dorsum on the flat table, dropping the whole trunk column (no positioner for the golden)
FIT_BODY_KG=29.5 blender -b --python fit_ct.py -- <dir> ../../Applications/CTSplenectomy/Assets/Resources/CT <fit.json>   # after the sag
python3 ../ct_splenectomy/pharaoh_profile_inputs.py <fit.json> golden
```

`sag.py` drops each trunk station by its lowest height (largest drop 0.089 m, `export_g8.json` `weight_sag.max_drop_m`), the whole column alike, so the body keeps its depth: midline depth 0.28 m at the xiphoid, 0.21 m mid-abdomen. Until #248 item 1 the drop faded out 0.2 m above the dorsum and left the ventral skin in place, so the trunk was 6-8 cm too deep (0.35 m at the xiphoid). `fit_g8.json` is fitted after the sag; `fit_ct.py` counts organ points above the skin as a negative gap. The golden CT pitch (`ct.fit.golden_pitch`, 7.75 deg) comes from `pitch_search.py` on a `-surgeryPitchDump` taken at pitch 0 on that fit. `sag.py` also adds the change of the welded face normal to each exported normal; without that the flank shades with its pre-sag normals and looks mottled (#248).

Since 2026-12-16 the golden uses `surg_g9.json`: `surg_p7.json` with the tied forelimbs flexed (elbow -75, carpus -50), because the extended fore paws reached 1.9 cm past the head end of the table (#225 POSTF13 p0 overview, user decision "앞다리 굽히기"; `DCL_PATIENT_TABLE_SPAN` in the self-test log reports each end). `TIES_ONLY=1` prints `SKIN_BOUNDS` for a quick pose check. The g9 export is carried onto the committed g8/p7 vertex layout before the sag, so the UVs, `skin_albedo.png` and the ultrasound poses stay unchanged: `blender -b --python remap_pose.py -- <committed skin.bytes> <g9 skin.bytes> <dir>/skin.bytes`, then `sag.py -- <dir>`. Record: `export_g9.json`. The re-export re-randomises the coat strands in `fibres.bytes` everywhere, not just on the forelimbs (0.9% kept their position), with the same coat statistics.

Current golden inputs: `shape_g9.json`, `hair_g7.json`, `coat_g5.json`, `surg_g9.json` (evening of 2026-12-23, user reports "the hair looks gone" and "too big for the table"). Record: `export_g11.json`.

- Coat: long hair again. `settle` lays each strand in the posed patient: it bends toward the real ground, stays outside the skin and rests on the table. The old `droop` bent hair toward the standing dog's ground, which is up for a dog on its back, so belly and leg feathering had to be left out. `real.py` runs these steps only when the hair JSON has the keys.
- Trunk: `body_fit` narrows the rib cage from 27.8 to 22 cm forward of the CT organs (x -0.04 m) and removes the shoulder swelling of the tied pose; tied volume 36.6 to 31.5 L. The ventral line over the incision and the CT fit are unchanged, so `fit_g8.json` stays valid.
- `sag.py` lays hair that ends below the table onto it.
- The skin albedo in git is unchanged: same vertex layout and same `coat_g5.json`.

Before that, on 2026-12-23, the golden used `hair_g6.json` and `coat_g5.json` (same shape and poses). Record: `export_g10.json`.

- Paws: the feathering of `hair_g5u` covered every limb bone and left 6-9 cm tufts on all four paws. `paw_bones` gives carpus and tarsus down their own 8 mm hair, and `feather.caudal_bones` sets the share of the feathering per bone, blended across the borders.
- Throat: `sag.py` used to fade the trunk drop to zero over the 6 cm of neck behind the jaw. The throat became a flat 45 degree ramp that read as a pale band with two straight edges, and the head stood 5 cm over the table. Now everything cranial of z 0.30 m (neck, head, forelimbs) takes one drop, the lowest height found there (0.048 m). The trunk caudal of it, and so the CT fit, is unchanged.
- Tone: wider melanin spread per strand and per patch, paler belly side, a shared 3 mm wave, and less saturated realtime gains for both strands and skin.

The committed albedo keeps the old vertex layout, so grade it from the ungraded gain-1.0 file with `export_unity.grade_skin` instead of taking the new export's albedo.

Copy the export into `Assets/Resources/PatientVisualsGolden/`. Remap both ultrasound poses with `remap_pose.py` as for Pharaoh. Then give each remapped pose the tied pose's trunk drop, `blender -b --python sag.py -- <pose dir> <unsagged tied export dir>`, so the ultrasound probe meets the skin where the re-fitted CT expects it (#259 review: probe-to-wall was +57 mm without it). Then regenerate DrapeClothCache, SpleenBedCache, SkinTopologyCache and OmentumMapCache in the same change. PoseSolveCache feeds only the V59 pose rig and is not used by either patient.

Since 2026-12-24 the golden is toned darker with `coat_g6.json` (`coat_g5.json` plus `realtime_tone_gain_linear`), because the full coat read too bright. After the grade, run
`blender -b --python tools/pharaoh_patient/tone.py -- <export folder> tools/pharaoh_patient/coat_g6.json` once. It scales the strand colours of all three poses and the skin under the coat; geometry, pads, nose, claws, inner ear and the clipped-field texture stay as they are. The committed albedo is toned too: it is the graded `coat_g5` albedo after `tone.py`.

Since 2026-12-25 the golden's ears are laid for a recumbent dog. `shape.py` folds them beside the cheek of the standing dog; turned on its back the patient kept that shape, so the ears stood 0.19 m above the table like fins, with the hair running from tip to root. After `tone.py`, export the same pose twice with `real.py` (few strands, small texture): `<flap>` with `shape_g9.json` and `<erect>` with the same file minus `ear_flap`. Then, with `ear_g1.json`:

```
blender -b --python ear_lay.py -- <dir> table <erect> <flap> ear_g1.json                        # tied pose
blender -b --python ear_lay.py -- <dir>/Poses/dorsal_relaxed table <erect> <flap> ear_g1.json
blender -b --python ear_lay.py -- <dir>/Poses/lateral cheek <erect> <flap> ear_g1.json          # one mesh for right and left side down
blender -b --python ear_lay.py -- <dir> flesh <erect> <flap> ear_g1.json                         # once: inner ear skin in skin_albedo.png
```

Only ear vertices and the strands rooted on them change; strand count, colours and radii stay. The step edits its input, so start from the un-laid files (commit 47be80800). Then regenerate DrapeClothCache (the golden's support heights change) and SkinTopologyCache (keyed on every skin point); the spleen bed cache does not read the ears.

### Hair over the ear rim (`ear_lay.py rim`)

The coat of the laid ear starts beside its outline and runs away from it, so the skin edge stayed bare. After the lay, once per pose:

```
blender -b --python ear_lay.py -- rim <dir> table <erect> <flap> ear_g1.json                    # also Poses/dorsal_relaxed; Poses/lateral with cheek
```

The skin at the outline also rises above the middle of the ear while the coat runs level, so the coat is buried there: such strands are lifted onto the skin. Strands of the underside, which nobody sees, are rooted along the outline instead. Only `fibres.bytes` changes (same strand count, colours, radii); no skin point moves, so no cache changes. It is not repeatable: start from the laid files (commit 574408a26).

Since 2026-12-26 `rim` also adds 7000 strands per ear: 4500 on the strip under the edge (`fringe_*`) and 2500 on the edge itself (`edge_*`), because the underside showed bare skin from table height. They come first in the file: the app blends the coat in file order without a depth test between strands, so strands that lie under others have to be written before them. The strand count therefore grows (300,000 to 314,000). It has to be the same in all three poses: the ultrasound guide swaps the coat meshes one for one.

### Cheek coat beside the ears (`ear_lay.py back`)

Before the lay the golden's ears hang folded on the cheek. Until 2026-12-26 the lay took every strand within `root_reach_m` (2 mm) of the ear for ear coat, so it carried off about 4,600 strands of the cheek under the ear and left a bare crescent, 7 to 10 mm wide, beside each ear. The lay now asks which skin a strand grows on. The committed coat was repaired in place: `back` reads the files from before the lay (commit f8593f9d1, `skin.bytes` and `fibres.bytes` of all three poses) and puts those strands back on their points.

```
blender -b --python ear_lay.py -- back <PatientVisualsGolden> <the same folder before the lay> ear_g1.json
```

Strand count, order and colours stay; no skin point changes, so no cache changes. The ears lose the 15 % of their strands that were not theirs and stay covered (compared at 3840x2400). It may run again. Not needed after a full export with the corrected lay.

### Pharaoh ears on the table (`ear_lay.py press`)

`ear_drop` of `shape_s64.json` shears the erect pinna inside its own plane, so on a supine patient the tip stood up as a hook with a notch. `press` starts from the erect pinna and bends it out of its plane over a cylinder at table height; strands turn with their triangles. Export the same pose twice with `real.py` (few strands, small texture): `<drop>` with `shape_s64.json` and `<erect>` with the same file minus `ear_drop`. Then, once per pose, from the files of commit ccfcb3848:

```
blender -b --python ear_lay.py -- press <dir> table <erect> <drop> ear_p1.json                  # also Poses/dorsal_relaxed
blender -b --python ear_lay.py -- press <dir>/Poses/lateral lateral <erect> <drop> ear_p1.json
blender -b --python ear_lay.py -- leaf <dir> <erect> <drop> ear_p1.json                         # once: skin of the concave side in skin_albedo.png (N417); a second run would darken it again
```

Skin points move: regenerate DrapeClothCache and SkinTopologyCache. The vacuum positioner is built from the lowest skin, so it follows the ears by itself.

### Half-open lids (`eye_lids.py`, both patients)

`export_unity.py` bakes the eye picture after `transform_apply`, which loses the object coordinates that `real.py` draws the iris in, and the socket has no lids: the export holds a lidless ball of one flat brown. `eye_lids.py` rewrites `eyes.bytes` (ball inside a half-open lid opening, lid shell running onto the skin beside it), `eye_albedo.png` and `eye_gloss.png` for a dog under anaesthesia. Values, sources and the reference photo: `eye_l2.json`, the same for both patients.

```
blender -b --python eye_lids.py -- <PatientVisualsGolden>  <eyes.bytes of 574408a26> eye_l2.json coat_g6.json
blender -b --python eye_lids.py -- <PatientVisualsPharaoh> <eyes.bytes of 574408a26> eye_l2.json coat_c17.json
```

The coat starts 10 mm or more from the lid edge, which left a bare patch beside the eye. `hair` lays short strands flat on the lids in the mean direction of the coat beside the eye, with its colours (`lid_hair_*` in `eye_l2.json`), the same ones in all three poses. It is the last step on `fibres.bytes` (after `rim` or `press`; `stray_white.py` may follow). A second run replaces the strands of the first:

```
blender -b --python eye_lids.py -- hair <PatientVisualsGolden>  eye_l2.json
blender -b --python eye_lids.py -- hair <PatientVisualsPharaoh> eye_l2.json
```

Only the two eye pictures again (N707): `blender -b --python eye_lids.py -- picture <PatientVisuals folder> eye_l2.json <coat json>`. `eye_rim.json` holds the dark
margin: thin, wider toward the outer corner, wet only beside the ball, with a round pink pit in the inner corner. Lids, hair and skin stay.

The Pharaoh's head lies up to 4.8 mm lower in the ultrasound poses than in the tied pose; the app moves the eyes with it (`PharaohPatient.SeatEyes`).

`eye_l2.json` (2026-12-28) opens the lids wider than `eye_l1.json` and widens the dark margin, because the golden's eye was a small black hole at the operator's view. `hair` also ends every strand of the coat before it crosses the opening (`lid_clear_over_m`): a tuft from the base of the golden's ear hid half the eye. The first command takes the lid hair of an earlier run off, so run `hair` after it.

### Hair on inside-out folds (`fold_hair.py`, both patients)

In front of each shoulder the skin of the tied pose folds over itself and shows its inner side, which had no hair. `fold_hair.py` finds such strips and grows hair on them that follows the coat beside them (values in `fold_f1.json`, the same for both patients). It puts the strands in front of the lid hair, so either tool may run again; each replaces its own strands.

### Sharply bent hair (`unkink.py`, golden)

In hollows (armpit, throat, between the thighs) the points of a strand were pushed off the skin one by one, some to each side, and the strand became a zigzag that looked like broken straw. `unkink.py` finds the regions with strands bent by more than 45 degrees and lays every strand there along the skin again: in the direction of the straight hair around the region, no longer and no higher than a share of the width of the hollow, ending where the skin folds. Root and colour stay. The tail is left out. All three poses; run it after every tool that writes `fibres.bytes`.

```
blender -b --python fold_hair.py -- <PatientVisualsGolden>  fold_f1.json
blender -b --python fold_hair.py -- <PatientVisualsPharaoh> fold_f1.json
```

### Grey patches in the gold (`warm_cream.py`, golden)

The coat's pigment varies in patches, and the palest ones were nearly neutral: a blue-grey stain under the jaw and on the cheek. `warm_cream.py` keeps the mean hair colour round every strand at or below a blue to red ratio of 0.24 and leaves its brightness (values in `warm_w1.json`). Run it once after the tools that add strands; a second run changes little.

```
blender -b --python warm_cream.py -- <PatientVisualsGolden> warm_w1.json
```

### End of the tail (`tail_tip.py`, golden)

The hair on the golden's tail is about 180 mm long up to the very end, where few strands grow. Single strands stood out past the tail and over the end of the table like drawn lines. `tail_tip.py` draws the strands that reach past the end of the tail's skin in toward their roots, the more the further they reach (values in `tail_t1.json`). The longest reach past the end falls from 215 / 226 / 203 mm to 65 / 65 / 64 mm (tied, dorsal relaxed, lateral). Each strand gets its own reach: with one reach for all, the tail ended in a straight cut. Strands that swing out more than 60 mm to the side are laid closer to the tail (at most 90 mm). Strand count, roots, colours and radii stay. It runs once, on files without a `tail_tip` entry in `export.json`.

The optional folder gives the tail its hair back first: an earlier `unkink.py` took the feathers between the thighs for a hollow and shortened them from 182 to 145 mm on average (tied), so the tail looked split in two. The hair before that is in commit 5c227c8d8. `unkink.py` now leaves the tail out.

```
blender -b --python tail_tip.py -- <PatientVisualsGolden> tail_t1.json [<folder with the earlier fibres.bytes of all poses>]
```

### Edge of the chest star (`star_edge.py`, Pharaoh)

The white of the skin texture ended in a hard, saw-toothed line, and brown strands stood on white skin, because the strands turned white over a wider band than the skin did. `star_edge.py` paints short hairs across the edge into `skin_albedo.png` and colours the strands of all three poses by the same share of white (values in `star_s1.json`). It moves and removes no strand. It runs once, on files without a `star_edge` entry in `export.json`; run `fold_hair.py` and `eye_lids.py hair` before it.

```
blender -b --python star_edge.py -- <PatientVisualsPharaoh> star_s1.json
```

The white tip of the tail had the same hard saw-toothed line (N337, 2026-12-28). `star_edge.py` with `tail_s1.json` treats it the same way: white and tan hairs mix over about 3 cm, the white end stays. Then `star_tone.json` and `tail_tone.json` give the skin under the white hair the cream of that hair (N355): it was a cold grey-white and read as metal in the shade. On the chest that was not enough, because the star lies in the shade of the neck: `star_tone2.json` warms its hair and skin once more (`strand_tone` is the factor on the hair). Seen from the head it was still a grey-green plate with five straight sides. `star_edge2.json` paints the edge again, wider and with the skin picture's own hairs kept (`grain`), and `star_tone3.json` takes the green out of the skin and the blue out of the hair (N355, N883). Run `pose_coat.py` after them.

### Pads that bulge (`paw_form.py`, both patients)

The painted pads lay on a sole that is flat to its border; from the operator's side a front paw looked cut off (N322, 2026-12-28). `paw_form.py` raises each painted pad to a low dome and rounds the border off, skin and hair together, in all three poses. No point is added. Run it last:

```
python3 paw_form.py -- <PatientVisuals folder> <golden|pharaoh> paw_form.json paw_j1.json
```

### Stray white hairs (`stray_white.py`, Pharaoh)

`real.py` jitters the edge of white markings per strand (`white_edge_noise` 0.25). Until 2026-12-26 the jitter also acted where there is no marking: a strand far from any white turned white with probability E[clip(-0.3 + 0.25 N, 0, 1)] = 1.40 %. Measured in the export: 1.35 to 1.45 % along the whole body, each four times as bright as the coat, seen as bright strands beside the eye. `real.py` now jitters only at a marking. The existing export was corrected in place: a white strand with less than 15 % white among its 40 neighbours takes the colour of a coat strand beside it. The chest star and the tail tip stay.

```
blender -b --python tools/pharaoh_patient/stray_white.py -- <PatientVisualsPharaoh>
```

No strand is removed, moved or thinned. The mean luminance of the coat falls by about 5 %. The golden has no white marking; there the same jitter gives 1.4 % slightly lighter strands inside its normal colour range, so its export stays.

## Shading of the stretched groin (work item N79, 2026-12-27)

The pose stretches the skin between thigh and belly. The mesh keeps ripples of 1 to 1.5 mm there, and in grazing light they showed as dark scratches on the flank. They are the same with shadows off, and no relief map is in use. `groin_shade.py` turns the vertex normals of that zone, up to the midline (N105: a dark crease ran from the tail end of the wound to the drape), toward the average of their neighbours (share 0.8, about 8 mm around). No point moves, so coat, drapes and wound stay. Folds where the skin turns by more than 25 to 45 degrees keep their shading. The values are a declared visual assumption.

```
blender -b --python tools/pharaoh_patient/groin_shade.py -- <PatientVisuals folder> tools/pharaoh_patient/groin_shade.json
```

`groin_fold.json` is a second run of the same tool (N149, 2026-12-27) for the crease between the far thigh and the belly. The pose crumples the mesh there into triangles under 1 mm that turn over each other, and their normals showed as dark hairline cracks from stage 1 to 4. Here the folds are smoothed too, with the full share. Run it after `groin_shade.json`. Pharaoh only: the golden's groin is covered by coat.

`chest_fold.json` is a third run (N155, N156, 2026-12-27) for the breastbone, both armpits and the upper forelimbs, where the pose with the forelimbs forward pleats the mesh and the ridges showed as a hard-edged prow. Run it after `groin_fold.json`. Pharaoh only, for the same reason.

`flank_fold.json` is a fourth run (N456, 2026-12-28) for the fold of skin from flank to thigh beside the hindmost teat. The normals of its pleats caught the lamp as bright hairlines in the shade. Run it after `chest_fold.json`. Pharaoh only: the golden's fold is covered by coat.

## Limb ropes on the limb (work item N83, 2026-12-27)

A tie was a round ring. It stood off the flat sides of the oval limb, and the coat went through it without giving way. `rope_fit.py` writes the outline of the limb under each wrap into `ties.json` (`ring`), which `LimbTies.cs` follows, and lays the hair under the wraps down (90 % of it lay within 13.1 mm of the skin at the golden's hocks, now within 1.6 mm; only hair rooted on the limb). It runs after all other hair tools, on the tied pose only. The drapes rest on the ropes: write the drape cache again afterwards.

```
blender -b --python tools/pharaoh_patient/rope_fit.py -- <PatientVisuals folder> tools/pharaoh_patient/rope_fit.json
```

### Pads on the soles (`paw_pads.py`, both patients)

`real.py` paints the whole sole in one flat colour and leaves it bare. On a dog on its back the soles face the viewer, so the front paw read as a cut-off stump. `paw_pads.py` paints four digital pads and the lobed main pad dark into `skin_albedo.png`, gives the skin between them the colour of the coat skin above the sole, and grows about 1,700 short hairs per paw there. Layout, colour and hair are in `paw_j1.json`, one layout per patient for the fore and the hind paw, the same for left and right.

```
blender -b --python paw_pads.py -- <PatientVisualsGolden>  golden  paw_j1.json
blender -b --python paw_pads.py -- <PatientVisualsPharaoh> pharaoh paw_j1.json
```

No skin point moves, so no cache changes. The new strands come first in the file. It runs once, on files without a `paw_pads` entry in `export.json`. Run it last, after `rope_fit.py`.

Coat hair of the toes that would lie across a pad ends where it reaches the pad (N102, 2026-12-27).

### Nose and unbaked texels (`nose_tidy.py`, both patients) and hair on a bare parting (`bare_hair.py`, golden)

The golden's skin texture was baked before `export_unity.fill_unbaked` existed: 6,879 skin triangles' texels were pure black and showed as specks on the face. `nose_tidy.py` fills them, gives small pieces of coat colour inside the nostrils the colour of the nose leather, and takes away the hair that grew on the leather (138 strands on the golden, 258 on the Pharaoh).

In the tied pose the golden's coat parts along the lip between neck and chest, and a bright line of bare skin showed from the head end. `bare_hair.py` looks at the patient from the head end, finds skin that no strand covers, and grows 12,184 short hairs of the coat's colour there. The Pharaoh has no such parting.

```
blender -b --python nose_tidy.py -- <PatientVisuals folder> nose_tidy.json
blender -b --python bare_hair.py -- <PatientVisualsGolden>  bare_hair.json
blender -b --python bare_hair.py -- <PatientVisualsGolden>  toe_hair.json
```

No skin point moves, so no cache changes. Each runs once, after `paw_pads.py`, in this order.

`toe_hair.json` (N972, golden): the same script plants 3,266 short hairs on the backs of the paws, where the toes were bald round the claws. `clear_m` keeps every hair 0.2 mm outside the skin.

## Nose leather (N206, N208)
`nose_leather.py` runs after `nose_tidy.py`, once per patient folder, with `nose_leather_golden.json` or `nose_leather_pharaoh.json`. It changes only `skin_albedo.png`:
the Pharaoh's leather takes a declared flesh colour (FCI standard 248 asks for flesh coloured, blending with the coat; https://www.fci.be/Nomenclature/Standards/248g05-en.pdf),
and on both patients the leather grows over the bare rim that lay between it and the coat.

### Shade painted into the coat (`even_coat.py`, golden)

The golden's strands took their colour from a picture that already had its folds in shade: in the armpits, at the root of the tail and inside the thighs the hair itself was up to half as bright as beside it, with a sharp border (N369, N209). With all lamp shadows and the contact shade switched off the armpit was still a black pool. `even_coat.py` compares the mean colour of each small area with that of its surroundings and takes most of the difference out, channel by channel; single dark strands stay, no strand moves, and the coat as a whole keeps its brightness. Values: `even_e1.json`, declared visual assumptions.

```
blender -b --python tools/pharaoh_patient/even_coat.py -- <PatientVisualsGolden> tools/pharaoh_patient/even_e1.json
```

### Place for the intravenous catheter (`iv_site.py`)

A drip line that ends under the shoulder reads as unfinished (N410). The room code draws tape and catheter; the patient gives the place: `ties.json` gets `iv` with three outlines of the far foreleg (both rims and the middle of a 25 mm tape, 48 points each), its axis and the front of the forearm. The coat there is cut to 4 mm over 44 mm and pressed flat under the tape. After `rope_fit.py` and `paw_form.py`, once per patient, tied pose only:

```
python3 iv_site.py -- <PatientVisuals folder> <golden|pharaoh> iv_site.json paw_form.json
```
- Hair under the strands (2026-12-29, N542): `under_coat.py` draws the lay of the nearest strands into the coat part of `skin_albedo.png`, whose flat brown read as a smooth board in the shade. `blender -b --factory-startup -P tools/pharaoh_patient/under_coat.py -- <PatientVisuals folder> tools/pharaoh_patient/under_coat.json`, once per patient, after every step that paints the skin or changes strands. The mean colour, the strands and the skin mesh stay.

`mouth_lining.py` (N559, 2026-12-29) takes the coat out of the mouth. At the corner of the golden's mouth the lips stand a little apart, and the surface 16 mm behind them had the colour of the coat and hair on it: a pale oval that read as a badly made eye. Skin between 25 and 95 mm behind the tip of the nose that sees less than 22 to 38 % of the world within 40 mm takes the colour of a dark lining and loses its hair, in all three poses alike. Texels that the lip outside also uses keep their colour. No point moves. Run it once per patient, before `eye_lids.py -- hair`. The values are declared visual assumptions, the same for both patients.

```
blender -b --python tools/pharaoh_patient/mouth_lining.py -- <PatientVisuals folder> tools/pharaoh_patient/mouth_lining.json
```

`nose_hair.py` (N665, 2026-12-29) takes the hair off the nose leather once more. `nose_tidy.py` did so first, but `nose_leather.py` and `nostril.py` changed the border of the leather and the nostrils after it, and a few pale strands crossed the golden's nostrils. Strands within 30 mm of the tip whose root lies on skin of the leather's colour go, in all three poses: golden 224, Pharaoh 209. No skin point and no texel changes. `blender -b --factory-startup -P tools/pharaoh_patient/nose_hair.py -- <PatientVisuals folder> tools/pharaoh_patient/nose_hair.json`, once per patient, after those two.

`skin_room.py` (N686, 2026-12-29) packs the pieces of the Pharaoh's skin picture closer. They used 9 % of the 4096 picture, so one texel was 0.77 mm and the skin
under the short coat looked like clay from 30 cm. Now they use 30 %: 0.26 mm on the head, 0.53 mm on the body. Points, normals and strands stay; only the picture
coordinates change, alike in all three poses. Order: `lay_even.py` (N694: 8,400 tangled strands between the eyes take the lay of the coat round them), `skin_room.py`, then
`under_coat.py` with `under_coat_room.json`. Each runs once; `export.json` says what has run.

The golden's picture is packed the same way (N700): 17 % of it was used, now 34 %, so 0.27 mm per texel on the head. Order for it: `skin_room.py`, `under_coat.py`, `eye_lids.py -- picture`.

`nose_edge.py` (N700, N701) then draws the border of the nose leather again, for both patients: `... -P nose_edge.py -- <PatientVisuals folder> nose_edge.json
nose_leather_<patient>.json`. The old picture had smeared it over 7 to 9 mm. It runs once.

`carpal_pad.py` (N728, Pharaoh) makes the pad behind the wrist bare dark leather: `... -P carpal_pad.py -- <PatientVisuals folder> carpal_pad.json`. The golden's coat covers that pad. It runs once.

`chin_hair.py` (N666, Pharaoh) plants short hair on the bare front of the lip below the nose, and `tail_lay.py` (N673, golden) turns steep strands of the tail toward the hair round them: `... -P <tool>.py -- <PatientVisuals folder> <tool>.json`. Each runs once, after the tools above. `groin_shade.py` with `flank_ridge.json` (N567, Pharaoh) rounds the shading of the ridge between belly and flank.

`ear_open.py` (N370) paints the open face of the golden's laid ears as pale skin and leaves only sparse hair on it: `... -P ear_open.py -- <PatientVisuals folder> ear_open.json`,
after `skin_room.py` and `under_coat.py`. It takes the same strands out of all three poses; no skin point moves. It runs once.

`lip_hair.py` (N714) lets the coat run over the gap at the corner of the golden's mouth, which read as an eye: `... -P lip_hair.py -- <PatientVisuals folder> lip_hair.json`. It adds strands to all three poses before the lid hair. It runs once.

`tail_lay.py -- <PatientVisualsPharaoh> paw_lay.json` once lays the short hair beside the Pharaoh's soles (N754), and `pad_grain.py -- <PatientVisualsPharaoh> pharaoh pad_grain.json` once puts leather grain on the painted pads (N753). Roots, lengths, count and skin points stay.

`sheath_form.py -- <PatientVisualsPharaoh> sheath_form.json` once rounds the Pharaoh's sheath in the tied pose (N659), and `dew_claw.py -- <PatientVisualsPharaoh> dew_claw.json` once adds the claws of the first digits in all three poses (N752). Both change skin points: write the drape, spleen bed and skin topology caches again afterwards.

`tail_taper.py -- <PatientVisualsPharaoh> tail_taper.json` once thickens the root of the Pharaoh's tail in all three poses (N795) and, in the two poses on the back, lets it lie on the table past the mat (N817); skin points move, so the start-up caches are written again.

`python3 skin_unfold.py <PatientVisuals folder> skin_unfold.json` once per patient, last of all, opens skin that a pose folded over itself (N834, N835), in all three poses. Faces lying upside down showed as jagged dark cracks. No point moves further than 6 mm; a few faces deep in a fold stay turned. `--dry` only prints. Skin points move, so the start-up caches are written again.

`pad_fringe.py` with `pad_fringe.json` lays short hair of the coat over the edge of the carpal pads, where the leather met the coat in one clean line. Roots, colours and the number of strands stay.

**Coat of the ultrasound poses (`pose_coat.py`, N890).** Each pose had been given a coat of its own at the first export, so strand *n* lay on another part of the body in every pose (92 % of the Pharaoh's strands and 90 % of the golden's more than 20 mm away). Tools that chose strands by number on the tied pose changed strangers in the other two: 111 hairs of the carpal pads ran from leg to leg, hair was taken away, turned and coloured in the wrong places. The Pharaoh's coats of `Poses/dorsal_relaxed` and `Poses/lateral` are now carried over from the tied pose, each point over the skin it lay on, each part at its own length, so strand *n* is the same hair in every pose. **Run it after any change to hair or skin**; `--check` writes nothing and fails when a part of a strand is more than 2 mm longer than in the tied pose. The golden keeps a coat of its own per pose (its long hair, laid for stretched legs, looked tangled on bent ones), so **its strands must never be chosen by number for another pose**; there `--check` compares the longest part of any strand with that of the tied pose. `pose_coat.py -- <PatientVisualsGolden> --own` gives them the colour of the tied strand at the same place of the skin and leaves out hair where the tied coat is bare (N895); run it after a change to the golden's tied coat. The golden's poses then differ in their number of strands.

`skin_patch.py` (N914, 2026-12-30) gives skin that was stretched over a few texels its own places in the Pharaoh's skin picture. On the chest and flanks one
texel covered up to 71 mm of skin, and the grain ran in zigzags. `blender -b --factory-startup -P skin_patch.py -- <PatientVisuals folder> skin_patch.json`
adds points at the end of the list in all three poses (the order and places of all others stay), takes the colour from the sound skin round each patch and draws
the grain along the hairs that grow there. Afterwards no moved skin has more than 1.12 mm per texel. It runs once, after `toe_claw.py`; write the start-up caches again.
