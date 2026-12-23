"""Yalnız açıq recovery recipient-ini və versioned backup cron runtime-ını birlikdə rotasiya edir."""
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import stat
import tempfile

import backup_crypto as crypto
import daily_backup as daily
import install_daily_schedule as installer
import one_time_backup as backup
import recovery_generation as generation


def build_profile(current, payload, now):
    """Yeni public açarı ayrıca yoxlanmış lokal kit sübutu ilə bağlayır; köhnə pin dəyişməz tarixçədə qalır."""
    expected={'recipient','recipient_sha256','expected_previous_sha256','generation_id','verified_local_at_utc'}
    if not isinstance(payload,dict) or set(payload)!=expected:raise ValueError('rotation_payload_invalid')
    crypto.validate_recipient(payload['recipient'])
    digest=hashlib.sha256(payload['recipient'].encode()).hexdigest()
    if digest!=payload['recipient_sha256'] or current!=payload['expected_previous_sha256']:
        raise ValueError('rotation_trust_pin_mismatch')
    value={'version':1,'generation_id':payload['generation_id'],'recipient_sha256':digest,
           'previous_recipient_sha256':current,'verified_local_at_utc':payload['verified_local_at_utc'],
           'activated_at_utc':now.isoformat()}
    return generation.validate(value)


def private_replace(path, raw):
    """Eyni qovluqda 0600 yazıb fsync/replace edir; yarım yazılmış etibar faylı saxlamır."""
    fd,name=tempfile.mkstemp(prefix='.recovery-rotation-',dir=path.parent)
    try:
        with os.fdopen(fd,'wb') as stream:
            os.fchmod(stream.fileno(),0o600);stream.write(raw);stream.flush();os.fsync(stream.fileno())
        os.replace(name,path)
        directory=os.open(path.parent,os.O_RDONLY|os.O_DIRECTORY)
        try:os.fsync(directory)
        finally:os.close(directory)
    finally:
        Path(name).unlink(missing_ok=True)


def rotate(root, payload, release, execute=False):
    """Schedule→backup lock sırası, private rollback və cron drift yoxlaması ilə tək yeni nəsli aktiv edir."""
    if root!=Path.home()/'.config/ecafe-backup':raise ValueError('unexpected_backup_root')
    crypto.private_directory(root)
    installer.test_release(release)
    installer.verify_cron_daemon()
    with daily.schedule_lock(root), daily.schedule_lock(root,'backup.lock'):
        config_path=root/'encryption.json';profile_path=root/'recovery-generation.json'
        config=daily.private_json(config_path)
        original=config_path.read_bytes()
        old_profile=profile_path.read_bytes() if profile_path.exists() else None
        current=generation.active_digest(root,backup.EXPECTED_RECIPIENT_DIGEST)
        if hashlib.sha256(config['recipient'].encode()).hexdigest()!=current or config.get('recipient_sha256')!=current:
            raise ValueError('existing_encryption_profile_inconsistent')
        profile=build_profile(current,payload,datetime.now(timezone.utc))
        original_cron=installer.read_crontab()
        if installer.BEGIN not in original_cron:raise ValueError('active_daily_schedule_required')
        updated_cron=installer.crontab_text(original_cron,installer.cron_command(release))
        receipt={'status':'planned','generationId':profile['generation_id'],
                 'previousRecipientSha256':current,'recipientSha256':profile['recipient_sha256'],
                 'runtime':str(release),'runtimeTestsPassed':True,'applicationRestarted':False,
                 'existingArchivesDeleted':False,'privateIdentityOnServer':False,'readKeyOnServer':False}
        if not execute:return receipt
        history=root/'recovery-rotations';history.mkdir(mode=0o700,exist_ok=True);crypto.private_directory(history)
        saved=history/profile['generation_id'];saved.mkdir(mode=0o700)
        crypto.write_new(saved/'encryption-before.json',original)
        crypto.write_new(saved/'crontab-before.txt',original_cron.encode())
        if old_profile is not None:crypto.write_new(saved/'generation-before.json',old_profile)
        new_config={**config,'recipient':payload['recipient'],'recipient_sha256':profile['recipient_sha256']}
        config_bytes=(json.dumps(new_config)+'\n').encode()
        profile_bytes=(json.dumps(profile)+'\n').encode()
        changed=False
        try:
            if config_path.read_bytes()!=original or installer.read_crontab()!=original_cron:
                raise ValueError('rotation_source_drift')
            if (profile_path.read_bytes() if profile_path.exists() else None)!=old_profile:
                raise ValueError('generation_source_drift')
            changed=True
            private_replace(profile_path,profile_bytes)
            private_replace(config_path,config_bytes)
            installer.replace_crontab(original_cron,updated_cron)
            if generation.active_digest(root,backup.EXPECTED_RECIPIENT_DIGEST)!=profile['recipient_sha256']:
                raise ValueError('generation_activation_not_verified')
            if daily.private_json(config_path)!=new_config:raise ValueError('encryption_activation_not_verified')
            receipt.update(status='activated',activatedAtUtc=profile['activated_at_utc'],rollbackDirectory=str(saved))
            crypto.write_new(saved/'activation-receipt.json',(json.dumps(receipt)+'\n').encode())
            return receipt
        except Exception:
            if changed:
                if config_path.read_bytes() not in (original,config_bytes) or installer.read_crontab() not in (original_cron,updated_cron):
                    raise ValueError('rollback_blocked_by_external_drift') from None
                actual_profile=profile_path.read_bytes() if profile_path.exists() else None
                if actual_profile not in (old_profile,profile_bytes):raise ValueError('rollback_blocked_by_profile_drift') from None
                private_replace(config_path,original)
                if old_profile is None:profile_path.unlink(missing_ok=True)
                else:private_replace(profile_path,old_profile)
                if installer.read_crontab()==updated_cron:installer.replace_crontab(updated_cron,original_cron)
            raise ValueError('generation_rotation_failed_original_restored') from None


def main():
    """Yalnız source bundle və public recipient metadatası alır; key/password qəbul etmir."""
    import sys
    import argparse
    parser=argparse.ArgumentParser();parser.add_argument('mode',choices=['plan','apply','backup']);args=parser.parse_args()
    try:
        payload=json.loads(sys.stdin.buffer.read(524289))
        root=Path.home()/'.config/ecafe-backup'
        release=installer.prepare_release(payload['files'])
        if args.mode=='backup':
            if generation.active_digest(root,backup.EXPECTED_RECIPIENT_DIGEST)!=payload['rotation']['recipient_sha256']:
                raise ValueError('expected_active_generation_missing')
            receipt=backup.execute(kind='manual')
            if receipt['recipient_sha256']!=payload['rotation']['recipient_sha256']:raise ValueError('backup_generation_mismatch')
            print(json.dumps({'status':'new_generation_backup_uploaded','receipt':receipt}),flush=True)
        else:
            print(json.dumps(rotate(root,payload['rotation'],release,args.mode=='apply')),flush=True)
        return 0
    except Exception as error:
        print(json.dumps({'status':'rotation_step_failed','errorType':type(error).__name__,
                         'reason':str(error) if type(error) is ValueError and len(str(error))<100 else 'details_withheld'}))
        return 1


if __name__=='__main__':
    raise SystemExit(main())
