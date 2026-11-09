"""Build a source-alpha ground-contact guide; never change wall artwork or its alpha."""
from pathlib import Path
from statistics import median
import argparse
import re
from PIL import Image

PROJECT = Path(__file__).resolve().parents[1]
DEFAULT_SOURCE = PROJECT / 'Assets/1Stage/MapGeneration/Props/SideBarrier.png'
DEFAULT_OUTPUT = DEFAULT_SOURCE.with_name('SideBarrierEdgeProfile.png')
ALPHA_THRESHOLD = 128
PROFILE_SMOOTH_RADIUS = 2


def generate(source: Path, output: Path) -> None:
    metadata = source.with_suffix('.png.meta').read_text(encoding='utf-8-sig')
    match = re.search(r'      rect:\s*serializedVersion: \d+\s*x: ([\d.]+)\s*y: ([\d.]+)\s*width: ([\d.]+)\s*height: ([\d.]+)', metadata)
    if not match:
        raise ValueError('Expected one imported sprite rectangle in the source .meta')
    x, y, width, height = map(lambda value: round(float(value)), match.groups())
    image = Image.open(source).convert('RGBA')
    cropped = image.crop((x, image.height-y-height, x+width, image.height-y))
    rows = []
    pixels = cropped.load()
    for row in range(height):
        opaque = [column for column in range(width) if pixels[column, row][3] >= ALPHA_THRESHOLD]
        rows.append(max(opaque)+1 if opaque else 0)
    filtered = []
    for row in range(height):
        neighbours = rows[max(0,row-PROFILE_SMOOTH_RADIUS):min(height,row+PROFILE_SMOOTH_RADIUS+1)]
        filtered.append(round(median(neighbours)))
    guide = Image.new('RGB', (1, height))
    guide.putdata([(round(edge/width*255),)*3 for edge in filtered])
    output.parent.mkdir(parents=True, exist_ok=True)
    guide.save(output)
    print(f'Generated silhouette guide {output} (1 x {height}); source artwork unchanged.')


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--source', type=Path, default=DEFAULT_SOURCE)
    parser.add_argument('--output', type=Path, default=DEFAULT_OUTPUT)
    args = parser.parse_args()
    generate(args.source, args.output)


if __name__ == '__main__':
    main()
