"""Reporting helper for UE-side pipeline scripts.

`print` from a -run=pythonscript commandlet does not reliably reach the log, so
every stage writes its findings to a file (and mirrors them through unreal.log).
"""
import os, json, traceback

import unreal

PROJECT_DIR = unreal.Paths.convert_relative_path_to_full(unreal.Paths.project_dir())
LOG_DIR = os.path.join(PROJECT_DIR, "Pipeline", "Logs")


class Report:
    def __init__(self, name):
        self.name = name
        self.lines = []
        self.data = {"stage": name, "ok": True, "steps": []}
        os.makedirs(LOG_DIR, exist_ok=True)
        self.txt_path = os.path.join(LOG_DIR, "%s.log" % name)
        self.json_path = os.path.join(LOG_DIR, "%s.json" % name)
        # Drop any previous report up front: if this run crashes the editor
        # before finish(), a stale file would otherwise be read as this run's
        # result. Absence of a report is itself the signal that the run died.
        for p in (self.txt_path, self.json_path):
            try:
                os.remove(p)
            except OSError:
                pass

    def log(self, msg):
        line = str(msg)
        self.lines.append(line)
        unreal.log("[%s] %s" % (self.name, line))

    def step(self, key, ok, detail=None):
        self.data["steps"].append({"key": key, "ok": bool(ok), "detail": detail})
        if not ok:
            self.data["ok"] = False
        self.log("%-46s %s%s" % (key, "OK" if ok else "FAIL",
                                 "" if detail is None else "  | %s" % detail))

    def set(self, key, value):
        self.data[key] = value

    def fail(self, msg, exc=None):
        self.data["ok"] = False
        self.data.setdefault("errors", []).append(msg)
        self.log("ERROR: %s" % msg)
        if exc is not None:
            tb = "".join(traceback.format_exception(type(exc), exc, exc.__traceback__))
            self.data.setdefault("tracebacks", []).append(tb)
            self.log(tb)

    def finish(self):
        with open(self.txt_path, "w", encoding="utf-8") as f:
            f.write("\n".join(self.lines) + "\n")
        with open(self.json_path, "w", encoding="utf-8") as f:
            json.dump(self.data, f, indent=1, ensure_ascii=False, default=str)
        self.log("report written: %s" % self.json_path)
        return self.data["ok"]
