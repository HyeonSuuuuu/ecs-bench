"""Methods.cs를 방법별 코드 조각으로 나눠 JSON으로 뽑는다. 측정용 Lap 줄은 뺀다."""
import json
import re
import sys

src = open(sys.argv[1], encoding="utf-8").read()
keys = ["direct", "request", "buffer", "queue", "stream", "map", "enable"]
parts = re.split(r"\n    // ─+ .*? ─+\n", src)
body = parts[1:]
out = {}
for key, part in zip(keys, body):
    lines = []
    for line in part.rstrip().split("\n"):
        if "Lap." in line:
            continue
        lines.append(line[4:] if line.startswith("    ") else line)
    text = "\n".join(lines).strip("\n")
    text = re.sub(r"\n{3,}", "\n\n", text)
    text = re.sub(r"\n}\s*$", "", text) if key == keys[-1] else text
    out[key] = text.rstrip()
json.dump(out, open(sys.argv[2], "w", encoding="utf-8"), ensure_ascii=False, indent=1)
print({k: len(v.splitlines()) for k, v in out.items()})
