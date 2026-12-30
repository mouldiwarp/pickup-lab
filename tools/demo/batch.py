"""Turns the captures from `gen.py <folder> --batch`, once synced into a demo library, into a finished batch.

    python3 tools/demo/batch.py <demo library folder>       writes batches/2026-12-14_TELE
"""
import json, os, re, sys

lib = sys.argv[1]
captures = json.load(open(os.path.join(lib, "db", "captures.json")))["captures"]
name = lambda c: re.sub(r"\.txt$", "", os.path.basename(c["rawPath"]))
master = next(c for c in captures if name(c) == "TELE_BRIDGE_A5")
units = {}
for c in sorted((c for c in captures if re.match(r"TELE_\d", name(c))), key=name):
    units.setdefault(name(c)[:8], []).append({"name": name(c), "captureId": c["id"], "pickupId": c["pickupId"],
                                              "measuredAt": c["measuredAt"], "metrics": c["metrics"]})
assert len(units) == 12, "sync the batch captures first"
batch = {
    "plan": {"referenceId": master["pickupId"], "baseName": "TELE_", "firstNumber": 1, "count": 12, "details": {},
             "tolerances": [{"metric": "resistance20C", "kind": "percent", "value": 5},
                            {"metric": "inductanceH", "kind": "percent", "value": 5}]},
    "referenceName": "TELE_BRIDGE_A5", "referenceCaptureId": master["id"], "referenceMetrics": master["metrics"],
    "startedAt": "2026-12-14T10:00:00.000Z", "finished": True,
    "units": [{"name": n, "runs": runs} for n, runs in units.items()],
}
folder = os.path.join(lib, "batches", "2026-12-14_TELE")
os.makedirs(folder, exist_ok=True)
json.dump(batch, open(os.path.join(folder, "batch.json"), "w"), indent=2)
