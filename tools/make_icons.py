"""Draw the MeshCep app icons (a wireframe cube). Run with the meshproc virtual environment."""

from pathlib import Path

from PIL import Image, ImageDraw

TARGET = Path(__file__).resolve().parent.parent / "src" / "MeshCep.Server" / "wwwroot" / "icons"
SIZE = 1024
BACKGROUND, LINE = (15, 20, 32), (61, 214, 198)


def main() -> None:
    image = Image.new("RGB", (SIZE, SIZE), BACKGROUND)
    draw = ImageDraw.Draw(image)
    top, upper_right, lower_right = (512, 192), (790, 352), (790, 672)
    bottom, lower_left, upper_left, centre = (512, 832), (234, 672), (234, 352), (512, 512)

    outline = [top, upper_right, lower_right, bottom, lower_left, upper_left, top]
    edges = list(zip(outline, outline[1:])) + [(centre, upper_left), (centre, upper_right), (centre, bottom)]
    for start, end in edges:
        draw.line([start, end], fill=LINE, width=34)
    for x, y in outline + [centre]:
        draw.ellipse([x - 34, y - 34, x + 34, y + 34], fill=LINE)

    TARGET.mkdir(parents=True, exist_ok=True)
    for size in (180, 512):
        image.resize((size, size), Image.LANCZOS).save(TARGET / f"icon-{size}.png")


if __name__ == "__main__":
    main()
