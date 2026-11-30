"""Monthly checkpoint upload and exact-calendar scoped expiry; no manual deletes."""

import calendar
from datetime import datetime, timedelta, timezone
import hashlib
import json
from pathlib import Path
import re
from zoneinfo import ZoneInfo

import backup_crypto as crypto
import rotate_upload_key as b2

UTC = timezone.utc
BAKU = ZoneInfo("Asia/Baku")
MONTHLY_PREFIX = b2.PREFIX + "monthly/"
CAPABILITIES = {"listFiles", "deleteFiles"}
NAME = re.compile(r"ecafe/monthly/(?P<month>[0-9]{4}-(?:0[1-9]|1[0-2]))/(?P<run>[0-9]{8}T[0-9]{6}Z-[0-9a-f]{8})/backup\.tar\.gz\.age")


# 6 teqvim ayi elave edir; 31 avqust kimi tarixler fevralin son gunune sixilir.
def expires_at(uploaded):
    local = uploaded.astimezone(BAKU)
    index = local.year * 12 + local.month - 1 + 6
    year, month = divmod(index, 12); month += 1
    day = min(local.day, calendar.monthrange(year, month)[1])
    return local.replace(year=year, month=month, day=day).astimezone(UTC)


# Ay source backup-in Baki vaxtina gore secilir, UTC gece serhedi yanlis aya kecirmir.
def checkpoint_month(receipt):
    return datetime.fromisoformat(receipt["started_at_utc"]).astimezone(BAKU).strftime("%Y-%m")


# Ayliq nuxse eyni sifreli byte-lardan yuklenir; source backup yeniden toplanmir, manual oxunmur.
def promote_monthly(root, receipt):
    import daily_backup as daily
    import one_time_backup as backup
    run = daily.validate_receipt(receipt)
    month = checkpoint_month(receipt)
    folder = root / "runs" / run
    crypto.private_directory(root / "runs"); crypto.private_directory(folder)
    if daily.private_json(folder / "receipt.json") != receipt: raise ValueError("daily_receipt_changed")
    name = MONTHLY_PREFIX + month + "/" + run + "/backup.tar.gz.age"
    saved = folder / "monthly-receipt.json"
    if saved.exists():
        previous = daily.private_json(saved)
        if previous.get("object_name") != name or previous.get("sha256") != receipt["sha256"]:
            raise ValueError("monthly_receipt_changed")
        return previous
    cipher = folder / "backup.tar.gz.age"
    if cipher.is_symlink() or cipher.stat().st_size != receipt["ciphertext_bytes"] or backup.digest(cipher) != receipt["sha256"]:
        raise ValueError("daily_ciphertext_changed")
    credentials, _ = b2.read_private_record(root)
    auth = b2.authorize(credentials["key_id"], credentials["application_key"])
    b2.verify_upload_authority(auth)
    uploaded = backup.upload_ciphertext(cipher, name, auth)
    monthly = {"status": "uploaded_readback_pending", "month": month, "source_run": run,
        "finished_at_utc": datetime.now(UTC).isoformat(), "readback_verified": False, "restore_verified": False, **uploaded}
    crypto.write_new(saved, (json.dumps(monthly) + "\n").encode())
    return monthly


# Ayliq hesab exact bucket/prefix ve list/delete ile mehduddur; read/write/admin artigi redd edilir.
def verify_authority(auth, now=None):
    now = now or datetime.now(UTC)
    storage = auth["apiInfo"]["storageApi"]; allowed = storage["allowed"]
    if set(auth["apiInfo"]) != {"storageApi"} or allowed.get("buckets") != [{"id": b2.BUCKET_ID, "name": b2.BUCKET}]:
        raise ValueError("monthly_bucket_mismatch")
    if allowed.get("namePrefix") != MONTHLY_PREFIX or storage.get("s3ApiUrl") != b2.ENDPOINT:
        raise ValueError("monthly_prefix_mismatch")
    if set(allowed.get("capabilities", [])) != CAPABILITIES or len(allowed.get("capabilities", [])) != len(CAPABILITIES):
        raise ValueError("monthly_capability_mismatch")
    expiry = auth.get("applicationKeyExpirationTimestamp")
    if type(expiry) is not int or not now.timestamp() * 1000 < expiry <= (now + timedelta(days=91)).timestamp() * 1000:
        raise ValueError("monthly_key_expired_or_unbounded")
    return auth["accountId"]


# Prefix metadata siyahisinda pagination/budget qorunur; hec bir ciphertext yuklenmir.
def list_versions(auth):
    token = auth["authorizationToken"]; base = auth["apiInfo"]["storageApi"]["apiUrl"]
    body = {"bucketId": b2.BUCKET_ID, "prefix": MONTHLY_PREFIX, "maxFileCount": 100}
    result, seen = [], set()
    for _ in range(20):
        page = b2.api_request(base + "/b2api/v4/b2_list_file_versions", token, body)
        result.extend(page["files"])
        if len(result) > 1000: raise ValueError("monthly_inventory_budget")
        name, file_id = page.get("nextFileName"), page.get("nextFileId")
        if not name and not file_id: return result
        if not name or not file_id or not name.startswith(MONTHLY_PREFIX) or (name, file_id) in seen:
            raise ValueError("monthly_inventory_cursor")
        seen.add((name, file_id)); body.update(startFileName=name, startFileId=file_id)
    raise ValueError("monthly_inventory_pages")


# Plan yalniz taninan encrypted monthly upload-lardan yaranir; manual, marker ve saxta metadata fail-closed olur.
def deletion_plan(files, now):
    valid, identities = [], set()
    for item in files:
        match = NAME.fullmatch(item.get("fileName", ""))
        if not match or item.get("action") != "upload": raise ValueError("unexpected_monthly_object")
        identity = item.get("fileId")
        if not isinstance(identity, str) or not identity or identity in identities: raise ValueError("invalid_monthly_file_id")
        identities.add(identity)
        stamp = item.get("uploadTimestamp")
        if type(stamp) is not int or stamp <= 0: raise ValueError("invalid_monthly_upload_time")
        uploaded = datetime.fromtimestamp(stamp / 1000, UTC)
        if uploaded > now + timedelta(minutes=5): raise ValueError("future_monthly_object")
        source = datetime.strptime(match["run"].split("-")[0], "%Y%m%dT%H%M%SZ").replace(tzinfo=UTC)
        if source.astimezone(BAKU).strftime("%Y-%m") != match["month"]: raise ValueError("monthly_source_month_mismatch")
        if (not re.fullmatch(r"[0-9a-f]{64}", item.get("fileInfo", {}).get("sha256", "")) or
            not re.fullmatch(r"[0-9a-f]{40}", item.get("contentSha1", "")) or
            type(item.get("contentLength")) is not int or not 0 < item["contentLength"] <= 2 * 1024**3):
            raise ValueError("invalid_monthly_metadata")
        valid.append((item, uploaded))
    due = [item for item, uploaded in valid if now >= expires_at(uploaded)]
    if due and not any(now - uploaded <= timedelta(days=35) for _, uploaded in valid):
        raise ValueError("fresh_monthly_checkpoint_required")
    if len(due) > 12: raise ValueError("monthly_delete_budget")
    return due


# Dar ayliq acar ile exact version ID silinir; manual/daily ucun delete API cagirisi yoxdur.
def collect_expired(root, now, apply=False):
    import daily_backup as daily
    record = daily.private_json(root / "monthly-retention.json")
    auth = b2.authorize(record["key_id"], record["application_key"])
    verify_authority(auth, now)
    inventory = list_versions(auth); plan = deletion_plan(inventory, now)
    if apply:
        base = auth["apiInfo"]["storageApi"]["apiUrl"]
        for item in plan:
            deleted = b2.api_request(base + "/b2api/v4/b2_delete_file_version", auth["authorizationToken"],
                {"fileName": item["fileName"], "fileId": item["fileId"]})
            if deleted.get("fileId") != item["fileId"] or deleted.get("fileName") != item["fileName"]:
                raise ValueError("monthly_delete_not_confirmed")
        remaining = {item["fileId"] for item in list_versions(auth)} if plan else set()
        if any(item["fileId"] in remaining for item in plan): raise ValueError("monthly_delete_still_visible")
    return {"status": "applied" if apply else "dry_run", "monthly_objects": len(inventory),
        "expired_monthly_objects": len(plan), "deleted": len(plan) if apply else 0, "manual_touched": False,
        "key_expiring": auth["applicationKeyExpirationTimestamp"] / 1000 - now.timestamp() < 14 * 86400}
