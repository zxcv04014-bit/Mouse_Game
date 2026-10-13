from pathlib import Path
from PIL import Image
import sys

captures = Path(__file__).resolve().parents[2] / "game_project_Mouse" / "Captures"
prefix = sys.argv[1] if len(sys.argv) > 1 else "SwordTimeline"
output = sys.argv[2] if len(sys.argv) > 2 else "SwordComboReviewed.gif"
duration = int(sys.argv[3]) if len(sys.argv) > 3 else 140
front = Image.open(captures / f"{prefix}Front.png").convert("RGB")
side = Image.open(captures / f"{prefix}Side.png").convert("RGB")
frames = []
for row in range(3):
    for col in range(10):
        box = (col * 256, row * 256, (col + 1) * 256, (row + 1) * 256)
        frame = Image.new("RGB", (512, 256))
        frame.paste(front.crop(box), (0, 0))
        frame.paste(side.crop(box), (256, 0))
        frames.append(frame)
frames[0].save(captures / output, save_all=True, append_images=frames[1:], duration=duration, loop=0)
print(captures / output)
