"""Owner-local B2 policy setup. Master credentials never leave this process for SSH."""

from datetime import datetime, timezone
import hashlib
import json
import sys
import uuid

import rotate_upload_key as b2
import backup_retention as monthly

DAILY_PREFIX = b2.PREFIX + "daily/"
MANUAL_PREFIX = b2.PREFIX + "manual/"
DAILY_RULE = {"fileNamePrefix": DAILY_PREFIX, "daysFromUploadingToHiding": 29,
              "daysFromHidingToDeleting": 1, "daysFromStartingToCancelingUnfinishedLargeFiles": None}


# API-den buraxilmis optional null saheleri ve qayda sirasi yanlis mismatch yaratmir.
def canonical_rules(rules):
    fields = ("daysFromUploadingToHiding", "daysFromHidingToDeleting", "daysFromStartingToCancelingUnfinishedLargeFiles")
    normalized = [{**rule, **{key: rule.get(key) for key in fields}} for rule in rules]
    return sorted(normalized, key=lambda rule: json.dumps(rule, sort_keys=True))


# Bos/broad/manual/monthly prefixli qaydani daraltmaq adi ile ezmir; yalniz exact daily qaydasini yenileyir.
def rules_plan(existing):
    rules = []
    for rule in existing:
        prefix = rule.get("fileNamePrefix")
        if not isinstance(prefix, str): raise ValueError("invalid_existing_rule")
        for protected in (MANUAL_PREFIX, monthly.MONTHLY_PREFIX):
            if protected.startswith(prefix) or prefix.startswith(protected): raise ValueError("protected_prefix_rule_requires_review")
        if prefix == DAILY_PREFIX: continue
        if DAILY_PREFIX.startswith(prefix) or prefix.startswith(DAILY_PREFIX): raise ValueError("overlapping_daily_rule_requires_review")
        rules.append(rule)
    return [*rules, dict(DAILY_RULE)]


# Bucket yalniz exact ID/ad ile secilir ve private qalmalidir; basqa bucket icazesi istifade olunmur.
def get_bucket(auth):
    base = auth["apiInfo"]["storageApi"]["apiUrl"]
    reply = b2.api_request(base + "/b2api/v4/b2_list_buckets", auth["authorizationToken"],
        {"accountId": auth["accountId"], "bucketId": b2.BUCKET_ID})
    values = reply["buckets"]
    if len(values) != 1 or values[0].get("bucketId") != b2.BUCKET_ID or values[0].get("bucketName") != b2.BUCKET or values[0].get("bucketType") != "allPrivate":
        raise ValueError("unexpected_bucket")
    return values[0]


# Manual fayllarin ancaq metadata fingerprint-i yadda saxlanir; ciphertext oxunmur ve adlar capa verilmir.
def manual_fingerprint(auth):
    base = auth["apiInfo"]["storageApi"]["apiUrl"]; token = auth["authorizationToken"]
    body = {"bucketId": b2.BUCKET_ID, "prefix": MANUAL_PREFIX, "maxFileCount": 100}
    rows, cursors = [], set()
    for _ in range(20):
        page = b2.api_request(base + "/b2api/v4/b2_list_file_versions", token, body)
        for item in page["files"]:
            if not item["fileName"].startswith(MANUAL_PREFIX): raise ValueError("manual_inventory_scope")
            rows.append((item["fileName"], item["fileId"], item.get("action"), item.get("contentSha1"), item.get("uploadTimestamp")))
        name, file_id = page.get("nextFileName"), page.get("nextFileId")
        if not name and not file_id:
            return len(rows), hashlib.sha256(json.dumps(sorted(rows)).encode()).hexdigest()
        if not name or not file_id or not name.startswith(MANUAL_PREFIX) or (name, file_id) in cursors:
            raise ValueError("manual_inventory_cursor")
        cursors.add((name, file_id)); body.update(startFileName=name, startFileId=file_id)
    raise ValueError("manual_inventory_budget")


# Revision CAS ile yalniz lifecycle sahesi yazilir; diger bucket ayarlari ve manual metadata deyismemelidir.
def apply_rules(auth, before):
    desired = rules_plan(before.get("lifecycleRules", []))
    inventory = manual_fingerprint(auth)
    if canonical_rules(before.get("lifecycleRules", [])) != canonical_rules(desired):
        base = auth["apiInfo"]["storageApi"]["apiUrl"]
        b2.api_request(base + "/b2api/v4/b2_update_bucket", auth["authorizationToken"],
            {"accountId": auth["accountId"], "bucketId": b2.BUCKET_ID,
             "ifRevisionIs": int(before["revision"]), "lifecycleRules": desired})
    after = get_bucket(auth)
    if canonical_rules(after.get("lifecycleRules", [])) != canonical_rules(desired): raise ValueError("lifecycle_readback_mismatch")
    for key in ("bucketType", "bucketInfo", "corsRules", "defaultServerSideEncryption", "fileLockConfiguration", "replicationConfiguration", "options"):
        if after.get(key) != before.get(key): raise ValueError("unrelated_bucket_setting_changed")
    if manual_fingerprint(auth) != inventory: raise ValueError("manual_inventory_changed")
    return {"manual_versions_unchanged": inventory[0], "daily_total_age_days": 30,
            "monthly_calendar_months": 6, "bucket_revision": after["revision"]}


# Admin yalniz lokal RAM-dadir; servere yeni exact monthly list/delete acari gedir, upload hesabi deyismir.
def configure(admin, apply=False, remote=None):
    if remote is None:
        from configure_daily_backup import remote_result
        remote = remote_result
    phase = "preflight"; created_name = None
    try:
        account = remote("retention-account")
        auth = b2.authorize(admin["key_id"], admin["application_key"])
        allowed = set(auth["apiInfo"]["storageApi"]["allowed"]["capabilities"])
        if auth["accountId"] != account["account_id"] or not {"listBuckets", "writeBuckets", "listFiles", "writeKeys"} <= allowed:
            raise ValueError("local_admin_permissions_required")
        before = get_bucket(auth); desired = rules_plan(before.get("lifecycleRules", []))
        if not apply:
            return {"status": "plan_only", "daily_prefix": DAILY_PREFIX, "daily_total_age_days": 30,
                "monthly_calendar_months": 6, "manual_excluded": True, "rule_changes": before.get("lifecycleRules", []) != desired}
        if not account.get("retention_verified"):
            phase = "monthly_key_creation_result_unknown"
            created_name = "ecafe-monthly-retention-" + datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ-") + uuid.uuid4().hex[:6]
            base = auth["apiInfo"]["storageApi"]["apiUrl"]
            created = b2.api_request(base + "/b2api/v4/b2_create_key", auth["authorizationToken"],
                {"accountId": auth["accountId"], "keyName": created_name, "capabilities": sorted(monthly.CAPABILITIES),
                 "bucketIds": [b2.BUCKET_ID], "namePrefix": monthly.MONTHLY_PREFIX, "validDurationInSeconds": 7776000})
            credentials = {"key_id": created["applicationKeyId"], "application_key": created["applicationKey"]}
            if monthly.verify_authority(b2.authorize(credentials["key_id"], credentials["application_key"])) != auth["accountId"]:
                raise ValueError("new_monthly_account_mismatch")
            phase = "monthly_key_installation_result_unknown"
            if remote("retention-install", credentials=credentials).get("status") != "retention_key_installed":
                raise ValueError("monthly_key_install_not_confirmed")
        phase = "daily_policy_update_or_verification"
        result = apply_rules(auth, before)
        phase = "monthly_runtime_test_or_activation"
        remote("prepare", recipient="ecafeadmin@gmail.com")
        remote("alert-test")
        test = remote("run-now")
        if test.get("status") != "uploaded" or test.get("monthly_status") != "uploaded" or test.get("retention_status") != "applied":
            raise ValueError("monthly_smoke_not_confirmed")
        remote("enable")
        return {"status": "verified_and_enabled", "manual_excluded": True, "master_stored": False,
            "monthly_key_prefix": monthly.MONTHLY_PREFIX, **result}
    except Exception:
        return {"status": "needs_review", "phase": phase, "created_key_name": created_name, "master_stored": False}


if __name__ == "__main__":
    try:
        payload = b2.read_input()
        outcome = configure(payload, apply="--apply" in sys.argv)
        print(json.dumps(outcome))
        raise SystemExit(0 if outcome["status"] in {"plan_only", "verified_and_enabled"} else 1)
    except Exception:
        print(json.dumps({"status": "setup_failed", "details_withheld": True}))
        raise SystemExit(1)
