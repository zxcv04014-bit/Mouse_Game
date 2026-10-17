from pathlib import Path
from PIL import Image
import sys

captures = Path(__file__).resolve().parents[2] / "game_project_Mouse" / "Captures"
prefix = sys.argv[1] if len(sys.argv) > 1 else "SwordTimeline"
output = sys.argv[2] if len(sys.argv) > 2 else "SwordComboReviewed.gif"
duration = int(sys.argv[3]) if len(sys.argv) > 3 else 140
front = Image.open(captures / f"{prefix}Front.png").convert("RGB")
comparison = sys.argv[4] if len(sys.argv) > 4 else None
side_name = f"{comparison}Front.png" if comparison else f"{prefix}Side.png"
side = Image.open(captures / side_name).convert("RGB")
if side.size != front.size:
    raise ValueError("Review sheets must have matching dimensions and sample counts")
frames = []
for row in range(front.height // 256):
    for col in range(front.width // 256):
        box = (col * 256, row * 256, (col + 1) * 256, (row + 1) * 256)
        frame = Image.new("RGB", (512, 256))
        frame.paste(front.crop(box), (0, 0))
        frame.paste(side.crop(box), (256, 0))
        frames.append(frame)
# GIF stores centiseconds. Distribute rounding instead of silently slowing/speeding
# every frame when reviewing timing-sensitive attacks (e.g. 32 ms -> always 30 ms).
durations = [max(10, round((i + 1) * duration / 10) * 10 - round(i * duration / 10) * 10)
             for i in range(len(frames))]
frames[0].save(captures / output, save_all=True, append_images=frames[1:], duration=durations, loop=0)
print(captures / output)
