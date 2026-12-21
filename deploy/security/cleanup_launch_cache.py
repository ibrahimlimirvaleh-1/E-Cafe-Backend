"""Explicit one-time 24h unused-build-cache cleanup; automatic 168h policy stays unchanged."""
from datetime import datetime, timezone
import argparse
import importlib
import importlib.util
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys

DEFAULTS = {
    ('builder', 'prune', '--force', '--filter', 'until=168h', '--keep-storage', '8GB'),
    ('builder', 'prune', '--builder', 'default', '--force', '--filter', 'until=168h', '--reserved-space', '8GB')}


def manual_command(approved):
    """Yalnız iki tanınmış lokal cache əmrinə bir dəfəlik 24 saat filtri verir; reserve və digər sərhədlər dəyişmir."""
    if tuple(approved) not in DEFAULTS:
        raise ValueError('unknown_cache_command')
    return tuple('until=24h' if item == 'until=168h' else item for item in approved)


def maintenance(expected_commit, execute=False):
    """Backup/disk kilidləri və inventory müqayisəsi altında yalnız regenerasiya olunan build cache-ni təmizləyir."""
    if not re.fullmatch('[0-9a-f]{40}', expected_commit) or os.getuid() != 1000:
        raise ValueError('unexpected_operator_context')
    spec = importlib.util.spec_from_file_location('cache_health', Path(__file__).resolve().parents[1] / 'api/verify_deployment_health.py')
    health = importlib.util.module_from_spec(spec); spec.loader.exec_module(health)
    health.wait_for_health(expected_commit, 30)
    cron = subprocess.run(['crontab', '-l'], capture_output=True, text=True, check=True, timeout=10).stdout
    paths = set(re.findall(r'/home/deploy/\.local/lib/ecafe-backup/[0-9a-f]{64}/disk_maintenance\.py', cron))
    if len(paths) != 1:
        raise ValueError('installed_disk_monitor_required')
    path = Path(paths.pop())
    if path.is_symlink() or path.stat().st_uid != os.getuid() or path.parent.stat().st_mode & 0o077:
        raise ValueError('untrusted_disk_runtime')
    sys.path.insert(0, str(path.parent))
    disk = importlib.import_module('disk_maintenance')
    root = Path('/home/deploy/.config/ecafe-backup')
    before_free = shutil.disk_usage(root).free
    command = manual_command(disk.approved_prune_command())
    if not execute or before_free >= 9 * 1024**3:
        return {'status': 'planned' if not execute else 'not_needed', 'freeBytes': before_free,
                'minimumUnusedHours': 24, 'reservedCache': '8GB', 'automaticPolicyChanged': False}
    with disk.shared.schedule_lock(root, 'disk-maintenance.lock'):
        with disk.backup_idle(root):
            before = disk.inventory_snapshot()
            p = subprocess.run([*disk.DOCKER, *command], capture_output=True, timeout=180)
            after = disk.inventory_snapshot()
            result = {'status': 'completed' if p.returncode == 0 and before == after else 'not_confirmed',
                'atUtc': datetime.now(timezone.utc).isoformat(), 'inventoryUnchanged': before == after,
                'freeBeforeBytes': before_free, 'freeAfterBytes': shutil.disk_usage(root).free,
                'minimumUnusedHours': 24, 'reservedCache': '8GB', 'automaticPolicyChanged': False,
                'backupStarted': False, 'notificationSentByThisTool': False}
            if result['status'] != 'completed':
                raise RuntimeError('cache_maintenance_not_confirmed')
    health.wait_for_health(expected_commit, 30)
    return result


def main():
    """Yalnız açıq --apply ilə birdəfəlik təmizlik edir; xam Docker çıxışı və build məzmunu çap olunmur."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--expected-commit', required=True)
    parser.add_argument('--apply', action='store_true')
    args = parser.parse_args()
    try:
        print(json.dumps(maintenance(args.expected_commit, args.apply)))
        return 0
    except Exception as error:
        print(json.dumps({'status': 'not_confirmed', 'errorType': type(error).__name__}))
        return 1


if __name__ == '__main__':
    raise SystemExit(main())
