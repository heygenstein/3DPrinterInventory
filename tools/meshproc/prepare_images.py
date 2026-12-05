"""Turn uploaded photos into JPEG files for the photogrammetry engine.

Usage: prepare_images.py <originals_dir> <images_dir>
Prints one JSON object: {"converted": n, "failed": ["0003.heic", ...]}

JPEG files are copied byte for byte, so their EXIF data (focal length etc.) stays untouched.
HEIC and PNG files are re-encoded; EXIF is carried over.
"""

import json
import shutil
import sys
from pathlib import Path

from PIL import Image
from pillow_heif import register_heif_opener


def prepare(source: Path, target_dir: Path) -> None:
    target = target_dir / (source.stem + ".jpg")
    if source.suffix == ".jpg":
        with Image.open(source) as image:
            image.load()  # decode fully, so truncated files are detected
        shutil.copyfile(source, target)
        return

    with Image.open(source) as image:
        exif = image.info.get("exif")
        rgb = image.convert("RGB")
    options = {"quality": 95, "subsampling": 0}
    if exif:
        options["exif"] = exif
    rgb.save(target, "JPEG", **options)


def main() -> None:
    originals, images = Path(sys.argv[1]), Path(sys.argv[2])
    register_heif_opener()

    shutil.rmtree(images, ignore_errors=True)
    images.mkdir(parents=True)

    converted, failed = 0, []
    for source in sorted(originals.iterdir()):
        if source.suffix not in (".jpg", ".png", ".heic"):
            continue
        try:
            prepare(source, images)
            converted += 1
        except Exception as error:  # one broken photo must not stop the others
            print(f"{source.name}: {error}", file=sys.stderr)
            failed.append(source.name)

    print(json.dumps({"converted": converted, "failed": failed}))


if __name__ == "__main__":
    main()
