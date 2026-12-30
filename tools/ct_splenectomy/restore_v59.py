# Restore the V59 patient assets kept outside git (Google Drive DCL-data/v59-appearance-20261116) into a Unity project.
# Usage: python3 -I tools/ct_splenectomy/restore_v59.py <downloaded v59-appearance-20261116 folder> <Applications/CTSplenectomy>
# Checks each manifest's own sha256, copies every listed file to the same Assets path, checks size, sha256 and .meta guid,
# then lists PatientVisuals.prefab references that no manifest covers (only in-git runtime files and Unity built-ins may remain).
# Adapted from the Windows operator's verified script (task dcl-v59-asset-management-20261116).
import hashlib, os, re, shutil, sys

MANIFESTS = {
    "MANIFEST-v59-appearance-20261116.tsv": "0b1e46e82a815870c78bd4deb043e24507a203a23b5338290f53c3fa8d693557",
    "MANIFEST-v59-pose-20261116.tsv": "860591a02de1cebab79b82bb922fe10db4a03af33fdc82cb91c8b48ee2d53057",
}

def sha(path):
    h = hashlib.sha256()
    with open(path, "rb") as f:
        for chunk in iter(lambda: f.read(1 << 20), b""):
            h.update(chunk)
    return h.hexdigest()

def main(src, dst):
    rows, bad, missing = [], [], []
    for name, digest in MANIFESTS.items():
        path = os.path.join(src, name)
        if sha(path) != digest:
            sys.exit(f"manifest sha256 mismatch: {name}")
        rows += [l.rstrip("\n").split("\t") for l in open(path, encoding="utf-8")][1:]
    for guid, rel, size, digest in rows:
        if ".." in rel.split("/") or os.path.isabs(rel):
            bad.append(("unsafe path", rel)); continue
        s, d = os.path.join(src, *rel.split("/")), os.path.join(dst, *rel.split("/"))
        if not os.path.exists(s):
            missing.append(rel); continue
        os.makedirs(os.path.dirname(d), exist_ok=True); shutil.copyfile(s, d)
        if os.path.getsize(d) != int(size) or sha(d) != digest:
            bad.append(("hash/size", rel)); continue
        if rel.endswith(".meta"):
            m = re.search(r"guid: ([0-9a-f]{32})", open(d, encoding="utf-8", errors="ignore").read())
            if not m or m.group(1) != guid:
                bad.append(("meta guid", rel))
    covered = {r[0] for r in rows}
    prefab = os.path.join(dst, "Assets", "Resources", "PatientVisuals", "PatientVisuals.prefab")
    refs = set(re.findall(r"guid: ([0-9a-f]{32})", open(prefab, encoding="utf-8").read())) if os.path.exists(prefab) else set()
    print(f"rows={len(rows)} copied_ok={len(rows)-len(bad)-len(missing)} missing={len(missing)} bad={len(bad)}")
    print(f"prefab refs outside the manifests (in-git runtime files and built-ins expected): {sorted(refs - covered)}")
    for b in bad: print("BAD", *b)
    for m in missing[:20]: print("MISSING", m)
    return 0 if not bad and not missing and refs else 1

if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__ or "usage: restore_v59.py <drive folder> <project>")
    sys.exit(main(sys.argv[1], sys.argv[2]))
