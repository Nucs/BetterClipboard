"""Draw the README gallery's pictures from the Microsoft Store listing's window captures.

Usage: python tools/readme/gallery.py [OUT_DIR]   (default: docs/images/gallery)

The captures (packaging/msix/Listing/Captures, CLAUDE.md section 3.5) are the windows of the Store listing's scenes,
cut from whole-screen captures by tools/readme/store-frames.py: the panel at 200 %, the text and image viewers at
300 %, each keeping its corner radius. The gallery shows each window scaled to a fixed width, with transparent rounded
corners at its own radius scaled the same way, like the README's other photos.

The gallery as committed was cut on 2026-11-15 from the listing's whole-screen screenshots of 2026-11-13 (0.2.11),
which are headline frames since 2026-12-02. Running this script draws the gallery again from the captures of
2026-12-02 (0.2.13), so its pictures change: do it when the README is to show them (the owner's call). The file names
must stay unique among every picture the README shows: the docs site copies them all into one folder
(docs/website-src/scripts/generate_pages.py refuses two pictures of the same name).
"""

from __future__ import annotations

import importlib.util
import pathlib
import sys

from PIL import Image, ImageDraw

ROOT = pathlib.Path(__file__).resolve().parents[2]
DEFAULT_OUT = ROOT / 'docs' / 'images' / 'gallery'

# store-frames.py owns the captures' format (the corner radius they keep): one reader for both tools. Its file name has
# a dash, so it is loaded by path rather than imported by name.
_spec = importlib.util.spec_from_file_location('store_frames', pathlib.Path(__file__).with_name('store-frames.py'))
store_frames = importlib.util.module_from_spec(_spec)
_spec.loader.exec_module(store_frames)

# name: (capture, width to scale to). The panel's captures go to 75 % (the panel at 150 %, as the gallery showed it
# until now): 838 -> 626, and 926 -> 692 with the groups column; the viewers to 1,200 pixels wide.
PICTURES = {
    'regex-search': ('2-search', 626),
    'group-view':   ('3-groups', 692),
    'claude-tab':   ('6-prompts', 626),
    'text-viewer':  ('4-text', 1200),
    'image-viewer': ('5-picture', 1200),
}


def rounded(im: Image.Image, radius: float) -> Image.Image:
    """The picture with transparent rounded corners, antialiased by drawing the mask at 4x and scaling it down.

    Args:
        im: the picture.
        radius: the corner radius in pixels.

    Returns:
        An RGBA copy with the corners cut.
    """
    scale = 4
    mask = Image.new('L', (im.width * scale, im.height * scale), 0)
    ImageDraw.Draw(mask).rounded_rectangle((0, 0, mask.width - 1, mask.height - 1), radius * scale, fill=255)
    out = im.convert('RGBA')
    out.putalpha(mask.resize(im.size, Image.LANCZOS))
    return out


def main(out_dir: pathlib.Path) -> int:
    """Write every picture as a PNG and print its size.

    Args:
        out_dir: the folder for the pictures.

    Returns:
        The exit code (0).

    Raises:
        SystemExit: With code 2 when a capture is missing (store-frames.py's load_capture says which).
    """
    out_dir.mkdir(parents=True, exist_ok=True)
    for name, (capture_name, width) in PICTURES.items():
        capture, radius, _ = store_frames.load_capture(capture_name)
        scale = width / capture.width
        # Scaled first, then rounded at the scaled radius: rounding first would blur the cut corners' edge.
        im = capture.resize((width, round(capture.height * scale)), Image.LANCZOS)
        im = rounded(im, max(radius * scale, 1))
        path = out_dir / f'{name}.png'
        im.save(path, optimize=True)
        print(f'{path.name}: {im.size[0]} x {im.size[1]}, {path.stat().st_size:,} bytes')
    return 0


if __name__ == '__main__':
    sys.exit(main(pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 else DEFAULT_OUT))
