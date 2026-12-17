#!/usr/bin/env python3
"""Read-only Linux/cgroup resource snapshot; no environment, credentials or queries."""
import argparse
import json
import os
from pathlib import Path
import shutil


def read_text(path):
    """Olcme fayli yoxdursa tehlukesiz namelum netice qaytarir."""
    try:
        return path.read_text(encoding="ascii").strip()
    except (OSError, UnicodeError):
        return None


def number(value):
    """Limitin max/namelum halini limitsiz fakt kimi yox, null kimi saxlayir."""
    try:
        return int(value)
    except (ValueError, TypeError):
        return None


def snapshot(proc=Path("/proc"), cgroup=Path("/sys/fs/cgroup"), disk=Path("/")):
    """Yalniz resurs saylarini oxuyur; hec bir xidmeti, prosesi ve ya konfiqi deyismir."""
    memory = {}
    for line in (read_text(proc / "meminfo") or "").splitlines():
        key, _, value = line.partition(":")
        if key in ("MemTotal", "MemAvailable"):
            parts = value.strip().split()
            parsed = number(parts[0]) if parts else None
            if parsed is not None:
                memory[key] = parsed * 1024
    quota = (read_text(cgroup / "cpu.max") or "").split()
    quota_value = number(quota[0]) if quota else None
    period = number(quota[1]) if len(quota) == 2 else None
    usage = shutil.disk_usage(disk)
    return {
        "boundary": "read-only current namespace; not a capacity/load-test conclusion",
        "cpu_count_visible": os.cpu_count(),
        "host_memory_bytes": memory,
        "disk_bytes": {"total": usage.total, "used": usage.used, "free": usage.free},
        "cgroup_v2": {
            "available": (cgroup / "cgroup.controllers").exists(),
            "memory_current": number(read_text(cgroup / "memory.current")),
            "memory_max": number(read_text(cgroup / "memory.max")),
            "cpu_quota_cores": quota_value / period if quota_value is not None and period else None,
            "pids_current": number(read_text(cgroup / "pids.current")),
            "pids_max": number(read_text(cgroup / "pids.max")),
            "memory_events": read_text(cgroup / "memory.events"),
        },
    }


def main():
    """Yalniz istifadecinin gosterdiyi disk yoluna aid olcunu JSON kimi cixarir."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--disk", type=Path, default=Path("/"))
    args = parser.parse_args()
    print(json.dumps(snapshot(disk=args.disk), indent=2))


if __name__ == "__main__":
    main()
