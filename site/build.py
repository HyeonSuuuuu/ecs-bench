"""측정 결과 JSON, 코드 조각, 글을 템플릿에 넣어 index.html을 만든다. 플레이어는 여러 번 돌린 결과의 중앙값을 쓴다."""
import glob
import json
import statistics
import sys
from pathlib import Path

root = Path(sys.argv[1])
site = root / "site"


def load(p):
    return json.loads(Path(p).read_text(encoding="utf-8"))


def merge(files):
    runs = [load(f) for f in files]
    out = runs[0]
    out["env"]["runs"] = len(runs)
    for i, row in enumerate(out["results"]):
        rows = [r["results"][i] for r in runs]
        totals = [r["total"] for r in rows]
        row["total"] = statistics.median(totals)
        row["lo"], row["hi"] = min(totals), max(totals)
        row["ok"] = all(r["ok"] for r in rows)
        for j, ph in enumerate(row["phases"]):
            ph["ms"] = statistics.median(r["phases"][j]["ms"] for r in rows)
    for i, row in enumerate(out["sync"]["rows"]):
        rows = [r["sync"]["rows"][i] for r in runs]
        row["blocked"] = statistics.median(r["blocked"] for r in rows)
        row["busyAlone"] = statistics.median(r["busyAlone"] for r in rows)
        row["ok"] = all(r["ok"] for r in rows)
    return out


runs = {}
player_files = sorted(glob.glob(str(root / "results" / "bench-player-r*.json")))
if player_files:
    runs["player"] = merge(player_files)
    runs["player"]["label"] = "빌드 (IL2CPP 릴리스)"
editor = root / "results" / "bench-editor.json"
if editor.exists():
    runs["editor"] = merge([editor])
    runs["editor"]["label"] = "에디터 (안전 검사 켜짐)"

owner = None
owner_files = sorted(glob.glob(str(root / "results" / "owner-player-r*.json")))
if owner_files:
    oruns = [load(f) for f in owner_files]
    owner = oruns[0]
    owner["env"]["runs"] = len(oruns)
    for i, row in enumerate(owner["rows"]):
        totals = [r["rows"][i]["total"] for r in oruns]
        row["total"] = statistics.median(totals)
        row["lo"], row["hi"] = min(totals), max(totals)
        row["schedule"] = statistics.median(r["rows"][i]["schedule"] for r in oruns)

texts = load(site / "texts.json")
data = {"runs": runs, "owner": owner, "code": load(site / "snippets.json"), **texts}
html = (site / "template.html").read_text(encoding="utf-8")
blob = json.dumps(data, ensure_ascii=False).replace("</", "<\\/")
(site / "index.html").write_text(html.replace("/*DATA*/", blob), encoding="utf-8", newline="\n")

if "--print" in sys.argv:
    for key, run in runs.items():
        print(key, run["env"])
        for r in run["results"]:
            print(f"  {r['method']:8}{r['n']:>7} {r['total']:.4f} ({r.get('lo', 0):.3f}~{r.get('hi', 0):.3f})",
                  " | ".join(f"{p['name']} {p['ms']:.4f}" for p in r["phases"]))
        for r in run["sync"]["rows"]:
            print(f"  sync {r['pipeline']} {r['busy']} {r['blocked']:.4f} busy {r['busyAlone']:.4f} ok={r['ok']}")
if "--print" in sys.argv and owner:
    for r in owner["rows"]:
        print(f"  owner par={r['parallel']} n={r['n']:>6} owned={r['owned']} {r['total']:.4f} ({r['lo']:.3f}~{r['hi']:.3f}) chunks={r['chunks']} sched={r['schedule']:.4f}")
print("ok", list(runs), len(blob))
