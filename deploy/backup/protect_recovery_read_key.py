"""Owner terminalından gələn dar B2 oxuma açarını yeni recovery kimliyinə şifrələyir."""
import argparse
from datetime import datetime, timezone
import hashlib
import json
from pathlib import Path
import urllib.error

import backup_crypto as crypto
import rotate_upload_key as b2
import recovery_read_policy


def protect(root, payload):
    """Açarı yalnız yaddaşda yoxlayır; diskə şifrəli yazır və owner parolu ilə yenidən açılmasını tələb edir."""
    phase = 'local_preflight'
    actual = []
    try:
        crypto.private_directory(root)
        if set(payload) != {'key_id', 'application_key'}:
            raise ValueError('invalid_input')
        recipient = (root / 'recipient.txt').read_text(encoding='ascii').strip()
        crypto.validate_recipient(recipient)
        digest = hashlib.sha256(recipient.encode()).hexdigest()
        proof = json.loads((root / 'identity-proof.json').read_text())
        if proof.get('status') != 'new_identity_verified' or proof.get('recipient_sha256') != digest:
            raise ValueError('identity_not_verified')
        if (root / 'ready.json').exists() or (root / 'b2-read-credentials.age').exists():
            raise ValueError('existing_artifact')
        phase = 'verifying_read_authority'
        auth = b2.authorize(payload['key_id'], payload['application_key'])
        actual = auth.get('apiInfo', {}).get('storageApi', {}).get('allowed', {}).get('capabilities', [])
        account, policy, caps = recovery_read_policy.verify(auth)
        record = {'version': 1, 'bucket': b2.BUCKET, 'bucket_id': b2.BUCKET_ID, 'endpoint': b2.ENDPOINT,
                  'prefix': b2.PREFIX, 'key_id': payload['key_id'], 'application_key': payload['application_key'],
                  'capabilities': caps, 'credential_policy': policy,
                  'expires_at_utc': datetime.fromtimestamp(auth['applicationKeyExpirationTimestamp'] / 1000, timezone.utc).isoformat()}
        age, _ = crypto.ensure_tools(root / ('age-' + crypto.VERSION))
        encrypted = crypto.encrypt_bytes(age, recipient, json.dumps(record).encode())
        crypto.write_new(root / 'b2-read-credentials.age', encrypted)
        phase = 'verifying_encrypted_credential_recovery'
        recovered = json.loads(crypto.decrypt_local(age, root / 'recovery-identity.age', encrypted))
        check = b2.authorize(recovered['key_id'], recovered['application_key'])
        if recovery_read_policy.verify(check, policy)[0] != account:
            raise ValueError('account_mismatch')
        ready = {'status': 'verified', 'tool': 'age', 'tool_version': crypto.VERSION,
                 'recipient_sha256': digest, 'read_capabilities': caps, 'credential_policy': policy,
                 'expires_at_utc': record['expires_at_utc'], 'private_identity_on_server': False,
                 'read_key_on_server': False, 'offline_copy_verified': False,
                 'production_restore_tested': False, 'backup_started': False,
                 'verified_at_utc': datetime.now(timezone.utc).isoformat()}
        crypto.write_new(root / 'ready.json', (json.dumps(ready) + '\n').encode())
        return ready
    except Exception as error:
        safe_caps = [value for value in actual if isinstance(value, str) and value.isalpha() and len(value) <= 64]
        return {'status': 'not_verified', 'phase': phase, 'observedCapabilityNames': safe_caps,
                'errorType': type(error).__name__,
                'httpStatus': error.code if isinstance(error, urllib.error.HTTPError) else None,
                'inputFormatValid': all(isinstance(payload.get(key), str) and 8 <= len(payload[key]) <= 512 for key in ['key_id','application_key']),
                'details': 'withheld', 'backup_started': False}


def main():
    """Secret açarı yalnız stdin-dən alır; CLI yalnız qorunan kit yolunu daşıyır."""
    parser = argparse.ArgumentParser()
    parser.add_argument('--kit', required=True)
    args = parser.parse_args()
    result = protect(Path(args.kit), b2.read_input())
    print(json.dumps(result))
    return 0 if result['status'] == 'verified' else 1


if __name__ == '__main__':
    raise SystemExit(main())
