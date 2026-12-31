"""Crops the regions of the app's own screenshots that the deck uses.
Usage: python crop-assets.py <folder with the source screenshots> <assets folder>
The crops are kept in assets/, so this only needs running again if the screenshots are retaken."""
import sys, os
from PIL import Image

CROPS = {
    # output name: (source file, left, top, right, bottom)
    "gantt-srtf.png": ("A-srtf-done.png", 22, 352, 1452, 516),
    "pipeline-blocked.png": ("A-parallel-running.png", 22, 262, 1380, 344),
    "pool-row.png": ("A-parallel-running.png", 22, 768, 1000, 866),
}

def main(src, out):
    os.makedirs(out, exist_ok=True)
    for name, (source, l, t, r, b) in CROPS.items():
        im = Image.open(os.path.join(src, source)).convert("RGB").crop((l, t, r, b))
        im.save(os.path.join(out, name), optimize=True)
        print(name, im.size)

if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
