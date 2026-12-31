"""Makes the crops named in screenshots.json (every candidate with a 'crop_px') into assets/crops/.
Usage: python crop-assets.py        (run from anywhere; build-deck.js also runs it)
Needs Pillow. A candidate whose source file is missing is skipped."""
import json, os, sys

HERE = os.path.dirname(os.path.abspath(__file__))


def crop_name(shot_id, source):
    return "%s--%s.png" % (shot_id, os.path.splitext(os.path.basename(source))[0])


def main():
    try:
        from PIL import Image
    except ImportError:
        print("Pillow is not installed: no crops made")
        return 0
    with open(os.path.join(HERE, "screenshots.json"), encoding="utf-8") as f:
        shots = json.load(f)
    out_dir = os.path.join(HERE, "assets", "crops")
    os.makedirs(out_dir, exist_ok=True)
    for shot_id, shot in shots.items():
        if shot_id.startswith("_"):
            continue
        for cand in shot.get("use", []):
            box = cand.get("crop_px")
            src = os.path.join(HERE, cand["file"])
            if not box or not os.path.exists(src):
                continue
            out = os.path.join(out_dir, crop_name(shot_id, cand["file"]))
            Image.open(src).convert("RGB").crop(tuple(box)).save(out, optimize=True)
            print("cropped", os.path.relpath(out, HERE))
    return 0


if __name__ == "__main__":
    sys.exit(main())
