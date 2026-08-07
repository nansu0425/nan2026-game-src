#!/usr/bin/env python3
"""Normalize Unreal ObjectExporterT3D Cascade exports for the Unity importer.

The exporter repeats object declarations: an early declaration owns nested
distribution objects while a later declaration contains the useful property
values.  This script keeps the richest occurrence of every referenced object
and emits only LOD0, which is the source system's highest-quality definition.
"""

from __future__ import annotations

import argparse
import json
import re
from dataclasses import dataclass, field
from pathlib import Path


BEGIN_RE = re.compile(r'^\s*Begin Object(?: Class=(?P<class>\S+))? Name="(?P<name>[^"]+)"')
PROPERTY_RE = re.compile(r'^\s*(?P<key>[A-Za-z_][A-Za-z0-9_]*(?:\([0-9]+\))?)=(?P<value>.*)$')
INDEX_RE = re.compile(r'^(?P<name>.+)\((?P<index>[0-9]+)\)$')


@dataclass
class Node:
    name: str
    class_name: str = ""
    properties: list[tuple[str, str]] = field(default_factory=list)
    children: list["Node"] = field(default_factory=list)

    @property
    def score(self) -> int:
        return len(self.properties) * 4 + sum(child.score + 1 for child in self.children)


def parse_t3d(path: Path) -> list[Node]:
    roots: list[Node] = []
    stack: list[Node] = []
    for raw in path.read_text(encoding="utf-8", errors="replace").splitlines():
        begin = BEGIN_RE.match(raw)
        if begin:
            node = Node(begin.group("name"), begin.group("class") or "")
            if stack:
                stack[-1].children.append(node)
            else:
                roots.append(node)
            stack.append(node)
            continue
        if raw.strip() == "End Object":
            if stack:
                stack.pop()
            continue
        if stack:
            prop = PROPERTY_RE.match(raw)
            if prop:
                stack[-1].properties.append((prop.group("key"), prop.group("value")))
    return roots


def walk(nodes: list[Node]):
    for node in nodes:
        yield node
        yield from walk(node.children)


def short_ref(value: str) -> str:
    quoted = re.findall(r"'([^']+)'", value)
    token = quoted[-1] if quoted else value.strip('"')
    token = token.rsplit(":", 1)[-1]
    return token.rsplit(".", 1)[-1]


def direct_map(node: Node) -> dict[str, str]:
    return dict(node.properties)


def indexed_refs(node: Node, prefix: str) -> list[str]:
    found: list[tuple[int, str]] = []
    for key, value in node.properties:
        match = INDEX_RE.match(key)
        if match and match.group("name") == prefix:
            found.append((int(match.group("index")), short_ref(value)))
    return [value for _, value in sorted(found)]


def node_payload(node: Node) -> dict:
    return {
        "name": node.name,
        "class": node.class_name.rsplit(".", 1)[-1],
        "properties": [{"key": key, "value": value} for key, value in node.properties],
    }


def normalize_file(path: Path, source_root: Path) -> dict:
    roots = parse_t3d(path)
    all_nodes = list(walk(roots))
    by_name: dict[str, list[Node]] = {}
    class_hint: dict[str, str] = {}
    for node in all_nodes:
        by_name.setdefault(node.name, []).append(node)
        if node.class_name:
            class_hint[node.name] = node.class_name

    def richest(name: str) -> Node:
        candidates = by_name.get(name)
        if not candidates:
            raise KeyError(f"{path.name}: referenced object is absent: {name}")
        node = max(candidates, key=lambda item: item.score)
        if not node.class_name:
            node.class_name = class_hint.get(name, "")
        return node

    systems = [node for node in roots if node.class_name.endswith("ParticleSystem")]
    if not systems:
        raise ValueError(f"{path.name}: ParticleSystem root is absent")
    system = max(systems, key=lambda item: len(indexed_refs(item, "Emitters")))
    emitter_names = indexed_refs(system, "Emitters")
    emitters = []
    for emitter_index, emitter_name in enumerate(emitter_names):
        emitter = richest(emitter_name)
        lod_names = indexed_refs(emitter, "LODLevels")
        if not lod_names:
            raise ValueError(f"{path.name}: {emitter_name} has no LOD levels")
        lod = richest(lod_names[0])
        lod_props = direct_map(lod)
        required_name = short_ref(lod_props["RequiredModule"])
        spawn_name = short_ref(lod_props["SpawnModule"])
        module_names = indexed_refs(lod, "Modules")
        type_name = short_ref(lod_props["TypeDataModule"]) if "TypeDataModule" in lod_props else ""
        referenced = [required_name, spawn_name, *module_names]
        if type_name:
            referenced.append(type_name)
        emitters.append({
            "index": emitter_index,
            "name": emitter_name,
            "class": emitter.class_name.rsplit(".", 1)[-1],
            "lod": lod.name,
            "required": required_name,
            "spawn": spawn_name,
            "typeData": type_name,
            "modules": module_names,
            "objects": [node_payload(richest(name)) for name in dict.fromkeys(referenced)],
        })

    return {
        "name": system.name,
        "source": path.relative_to(source_root).as_posix(),
        "emitterCount": len(emitters),
        "emitters": emitters,
    }


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("source", type=Path, help="FX Reference directory containing T3D files")
    parser.add_argument("output", type=Path, help="normalized JSON output")
    args = parser.parse_args()

    files = sorted(args.source.rglob("*.t3d"))
    systems = []
    failures = []
    skipped = 0
    for path in files:
        try:
            systems.append(normalize_file(path, args.source))
        except ValueError as exc:
            if "ParticleSystem root is absent" in str(exc):
                skipped += 1
                continue
            failures.append(str(exc))
        except KeyError as exc:
            failures.append(str(exc))

    payload = {
        "schemaVersion": 1,
        "sourceFormat": "Unreal Engine 5.1 ObjectExporterT3D / Cascade LOD0",
        "systemCount": len(systems),
        "emitterCount": sum(item["emitterCount"] for item in systems),
        "nonParticleT3dSkipped": skipped,
        "systems": systems,
        "failures": failures,
    }
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(payload, ensure_ascii=False, indent=2) + "\n", encoding="utf-8")
    print(f"CASCADE_NORMALIZED systems={len(systems)} emitters={payload['emitterCount']} skipped={skipped} failures={len(failures)}")
    for failure in failures:
        print(f"WARNING {failure}")
    return 1 if failures else 0


if __name__ == "__main__":
    raise SystemExit(main())
