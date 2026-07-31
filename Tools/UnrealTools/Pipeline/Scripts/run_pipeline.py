"""Entry point run inside a single UE editor session.

Executes every UE-side stage in order so the pipeline pays the ~25s editor
start-up cost once instead of per stage. Each stage writes its own report to
Pipeline/Logs/<stage>.json; this script writes a roll-up to pipeline_run.json.

Invoked by run.ps1:
  UnrealEditor-Cmd.exe <uproject> -run=pythonscript -script=run_pipeline.py
                       -unattended -nosplash -AllowCommandletRendering
"""
import os, sys, json, runpy, traceback

HERE = os.path.dirname(os.path.abspath(__file__))
sys.path.insert(0, HERE)

import unreal
import pipeline_config as cfg

STAGES = [
    ("stage2_acquire", "import a skeletal mesh carrying the source skeleton"),
    ("stage3_retarget", "import animations, build IK Rigs, configure the retargeter"),
    ("stage4_batch", "configure ops and batch-retarget every clip"),
    ("stage5_export", "export retargeted clips (and optionally the mesh) to FBX"),
]

summary = {"options": cfg.OPTIONS, "stages": [], "ok": True}


def stage_report(name):
    p = os.path.join(cfg.LOGS_DIR(), "%s.json" % name)
    try:
        with open(p, "r", encoding="utf-8") as f:
            return json.load(f)
    except (OSError, ValueError):
        return None


unreal.log("=== Retargeter pipeline: %d stages, options=%s" % (len(STAGES), cfg.OPTIONS))

for name, desc in STAGES:
    unreal.log("--- stage %s: %s" % (name, desc))
    entry = {"stage": name, "description": desc}
    try:
        runpy.run_path(os.path.join(HERE, "%s.py" % name), run_name="__main__")
        entry["raised"] = None
    except Exception as e:  # noqa: BLE001 - one stage failing must not hide the rest
        entry["raised"] = "%s: %s" % (type(e).__name__, e)
        entry["traceback"] = traceback.format_exc()
        unreal.log_error("stage %s raised: %s" % (name, e))

    rep = stage_report(name)
    entry["report_found"] = rep is not None
    entry["ok"] = bool(rep and rep.get("ok")) and entry["raised"] is None
    if rep:
        entry["failed_steps"] = [s["key"] for s in rep.get("steps", []) if not s["ok"]]
    summary["stages"].append(entry)

    if not entry["ok"]:
        summary["ok"] = False
        unreal.log_error("stage %s FAILED -- stopping" % name)
        break
    unreal.log("--- stage %s OK" % name)

out = os.path.join(cfg.LOGS_DIR(), "pipeline_run.json")
os.makedirs(cfg.LOGS_DIR(), exist_ok=True)
with open(out, "w", encoding="utf-8") as f:
    json.dump(summary, f, indent=1, ensure_ascii=False, default=str)

unreal.log("=== pipeline %s -- roll-up: %s" % ("OK" if summary["ok"] else "FAILED", out))
