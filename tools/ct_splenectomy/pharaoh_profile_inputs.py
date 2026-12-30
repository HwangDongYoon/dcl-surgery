"""Write the Pharaoh Hound patient inputs (issue #178) into SurgeryProfile.json from the fit_ct.py result.

Usage: python3 tools/ct_splenectomy/pharaoh_profile_inputs.py <fit.json> [golden]
Re-running replaces the earlier Pharaoh entries; nothing else in the registry changes.
"""
import json
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
REGISTRY = ROOT / "Applications/CTSplenectomy/Assets/Resources/SurgeryProfile.json"
TAG = "pharaoh-patient.2"
SOURCE = {
    "id": "pharaoh-exterior-178",
    "title": "Pharaoh Hound exterior (issue #178): original parameterised Blender work on the MIT musculoskeletal-dog skin, exported in tied dorsal recumbency at real breed size, and the CT organ-frame fit into it (fit_ct.py: uniform scale, ventral lift and craniocaudal placement)",
    "sourceSpecies": "none",
    "limitation": "Synthetic exterior at FCI-St. 248 breed size (withers about 0.56 m), not a measured animal. The CT organs come from CT 66053 (a smaller dog), scaled uniformly to a declared 22.5 kg liver and placed under the window by declared rules; outside the window they may cross the unseen flank of the narrow trunk; organ shapes are not breed-calibrated. clinicalValidation=false.",
}


def parameter(pid, value, unit, rationale, uncertainty, consumer, version):
    return {"id": pid, "value": value, "unit": unit, "classification": "engineering", "sourceId": SOURCE["id"],
            "rationale": rationale, "uncertainty": uncertainty, "minimum": value, "maximum": value,
            "consumer": consumer, "version": version}


def main():
    fit = json.loads(Path(sys.argv[1]).read_text())
    doc = json.loads(REGISTRY.read_text(encoding="utf-8"))
    if TAG not in doc["profileVersion"].split("+"):
        doc["profileVersion"] += "+" + TAG
    version = doc["profileVersion"]
    world = "Applications/CTSplenectomy/Assets/Surgery/Runtime/SurgeryWorld.cs"
    profile = "Applications/CTSplenectomy/Assets/Surgery/Runtime/SurgeryProfile.cs"
    fit_note = ("fit_ct.py window fit (issue #178). Organs draw only inside the access window (CapsuleSurface _InSitu) and the anatomy view hides the exterior, so the fit sets what is seen: "
                "scale from the liver of a 22.5 kg dog (declared: Pharaoh 20-25 kg, liver 3%% of body weight, 1.05 g/cm3) over the CT liver 264.1 cm3 (joint-partition export), giving %.0f cm3; "
                "the incision's cranial end (CT field centre z 0.0674 + cut.half_length 0.103, scaled) on the Pharaoh xiphoid (local z %.3f m, BONEXiphoid_cartilage.stl), as a splenectomy celiotomy starts at the xiphoid (Fossum, Small Animal Surgery 5th ed.); "
                "lift %.4f m so the highest organ point under the window lies %.3f m (declared body wall) under the ventral skin. The deep, V-shaped sighthound trunk is narrower than the scaled organ block outside the window, so organs there may cross the unseen flank. "
                "The table is not part of the CT fit; the camera, drape and field inputs move with the organs." % (fit["liver_cm3"], fit["xiphoid_z"], fit["ty"], fit.get("wall", 0.010)))
    new = [
        parameter("ct.fit.pharaoh_scale", round(fit["s"], 4), "ratio", "Uniform CT-frame scale for the Pharaoh Hound patient. " + fit_note,
                  "Body weight 20-25 kg and liver fraction 3-4%% give about +/-10%% in scale; one CT, one synthetic exterior. Organ volume scales by s^3 (%.2f)." % (fit["s"] ** 3), profile, version),
    ]
    for axis, value in zip("xyz", fit["pivot"]):
        new.append(parameter("ct.fit.pharaoh_pivot." + axis, round(value, 4), "m", "Fixed point of the Pharaoh CT fit (%s): y = CT table contact + lift / (1 - scale), which with the scale moves the CT frame by the lift; x and z 0 (the root offset places the exterior). " % axis + fit_note,
                             "Lift from 4000 samples per organ; 0.1 mm rounding.", profile, version))
    for axis, value in zip("xyz", fit["offset"]):
        new.append(parameter("patient.pharaoh_fit.offset." + axis, round(value, 4), "m", "Root position of the Pharaoh exterior in the CT world (%s): back on the CT table contact, midline at x 0, craniocaudal placement from the xiphoid incision rule. " % axis + fit_note,
                             "Xiphoid cartilage spans 16 mm craniocaudally; 0.1 mm rounding.", world, version))
    new.append(parameter("patient.pharaoh.fibre_roughness", 0.36, "ratio", "Coat strand roughness for DCL/V59SourceFibre (colour alpha), the value of the V59 regional coat; the Pharaoh Cycles coat uses bsdf_roughness 0.22 with a different hair model, so the V59 real-time value is kept. Uncalibrated display design.",
                         "Display design; judged on native screenshots.", world, version))
    new.append(parameter("patient.pharaoh.eye_smoothness", 0.9, "ratio", "Smoothness of the Pharaoh eye surface (wet cornea), real-time stand-in for the Cycles eye (roughness 0.02 plus a clear coat). Uncalibrated display design.",
                         "Display design; judged on native screenshots.", world, version))
    new.append(parameter("camera.pharaoh_focus_depth", 0.057, "m", "Depth of the Pharaoh camera focus below its field skin: the default patient's skin-to-focus depth, (CT body ventral maximum y 0.079 m - camera.focus_y 0.04 m) x ct.fit.scale 1.465 = 0.057 m, so the Pharaoh field frames as the default one does.",
                         "Derived display framing; judged on native screenshots.", world, version))
    new.append(parameter("sweep.pharaoh_prep_half_x", 0.045, "m", "Half width of the Pharaoh scrub spiral, real size (not CT-fit scaled). The narrow keel turns near vertical past its ventral surface: on the p7 skin across field z +/-0.11 m, a station at 0.045 m needs at most about 46 deg of camera elevation to be seen past the midline, below camera.operative_elevation 50 deg; at 0.06 m it needs up to 75 deg. The CT-fit sweep.prep_half_x (0.088 m here) would place stations on hidden flank skin. Teaching fixture, not a clinical clip margin.",
                         "Skin profile in 6 mm bins; judged against the continuous self-test spiral coverage.", world, version))
    new.append(parameter("camera.pharaoh_view_distance_ratio", 1.3, "ratio", "Distance multiplier for the Pharaoh's non-overview camera views from stage 6 (opened abdomen) on. Its field climbs about 13 cm toward the xiphoid along the 28 cm incision, so the wound wall faces the camera and the default distances cropped the wound under the top panel on native 1600x1000 captures. Uncalibrated display design.",
                         "Display design; judged on native screenshots of stages 6-13.", world, version))
    ids = {p["id"] for p in new}
    doc["parameters"] = [p for p in doc["parameters"] if p["id"] not in ids] + new
    doc["sources"] = [s for s in doc["sources"] if s["id"] != SOURCE["id"]] + [SOURCE]
    REGISTRY.write_text(json.dumps(doc, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print("wrote", len(new), "Pharaoh inputs; profileVersion", version)


GOLDEN_SOURCE = {
    "id": "golden-exterior-125",
    "title": "Golden retriever exterior (issue #125): original parameterised Blender work on the MIT musculoskeletal-dog skin (tools/pharaoh_patient shape_g8/hair_g4/coat_g2), exported in the Pharaoh tied dorsal pose, and the CT organ-frame fit into it (fit_ct.py with FIT_BODY_KG 29.5)",
    "sourceSpecies": "none",
    "limitation": "Synthetic exterior on the same skeleton as the Pharaoh export, reshaped toward FCI-St. 111; not a measured animal. CT organs from CT 66053 scaled to a declared 29.5 kg liver (AKC 25-34 kg midpoint); outside the window they may cross the unseen flank.",
}


def golden():
    """Only the CT fit keys differ for the golden; camera, sweep, coat and positioner inputs are shared with the Pharaoh export (same skeleton)."""
    fit = json.loads(Path(sys.argv[1]).read_text())
    doc = json.loads(REGISTRY.read_text(encoding="utf-8"))
    tag = "golden-patient.1"
    if tag not in doc["profileVersion"].split("+"):
        doc["profileVersion"] += "+" + tag
    version = doc["profileVersion"]
    world = "Applications/CTSplenectomy/Assets/Surgery/Runtime/SurgeryWorld.cs"
    profile = "Applications/CTSplenectomy/Assets/Surgery/Runtime/SurgeryProfile.cs"
    note = ("fit_ct.py window fit (issue #125): scale from the liver of a 29.5 kg dog (declared: golden retriever 25-34 kg, liver 3%% of body weight, 1.05 g/cm3) over the CT liver 264.1 cm3, "
            "giving %.0f cm3; incision cranial end on the xiphoid (local z %.3f m); lift %.4f m so the highest organ point under the window lies %.3f m under the ventral skin."
            % (fit["liver_cm3"], fit["xiphoid_z"], fit["ty"], fit.get("wall", 0.010)))
    src = GOLDEN_SOURCE["id"]
    new = [dict(parameter("ct.fit.golden_scale", round(fit["s"], 4), "ratio", "Uniform CT-frame scale for the golden patient. " + note,
                          "Body weight 25-34 kg gives about +/-5%% in scale; one CT, one synthetic exterior. Organ volume scales by s^3 (%.2f)." % (fit["s"] ** 3), profile, version), sourceId=src)]
    for axis, value in zip("xyz", fit["pivot"]):
        new.append(dict(parameter("ct.fit.golden_pivot." + axis, round(value, 4), "m", "Fixed point of the golden CT fit (%s), as ct.fit.pharaoh_pivot. " % axis + note,
                                  "Lift from 4000 samples per organ; 0.1 mm rounding.", profile, version), sourceId=src))
    for axis, value in zip("xyz", fit["offset"]):
        new.append(dict(parameter("patient.golden_fit.offset." + axis, round(value, 4), "m", "Root position of the golden exterior in the CT world (%s), as patient.pharaoh_fit.offset. " % axis + note,
                                  "Xiphoid cartilage spans 16 mm craniocaudally; 0.1 mm rounding.", world, version), sourceId=src))
    ids = {p["id"] for p in new}
    doc["parameters"] = [p for p in doc["parameters"] if p["id"] not in ids] + new
    doc["sources"] = [s for s in doc["sources"] if s["id"] != src] + [GOLDEN_SOURCE]
    REGISTRY.write_text(json.dumps(doc, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print("wrote", len(new), "golden inputs; profileVersion", version)


if __name__ == "__main__":
    golden() if sys.argv[2:3] == ["golden"] else main()
