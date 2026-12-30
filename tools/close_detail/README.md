# Close-view layer

`tiles.py` draws small tiling pictures of fine surface from random numbers; `Surgery/Runtime/CloseDetail.hlsl` lays them over a surface.
They are drawn, not photographed, and no size in them is measured. Values live in `SurgeryProfile.json` (`skin.detail_*`, `support.detail_*`).

    <Blender's python3.13, or any with numpy> tools/close_detail/tiles.py Applications/CTSplenectomy/Assets/Resources/CloseDetail [kind ...]

The script prints the mean square slope of each picture; it goes into `<id>slope_square`.

## Looked at (observation only, nothing copied into the project)

| Source | Rights | Seen |
|---|---|---|
| https://wellcomecollection.org/works/raqne6gg, "Neutering operation being carried out on dog", Royal Veterinary College | CC BY-NC 4.0 | Cotton swab: weave barely visible, uneven, with soft creases and a turned edge. Green cotton drape: sharp fold lines from packing, many fine parallel puckers beside each seam, wide stitched hem. Clipped skin: pale, even at arm's length, fine folds only where it is pulled |
