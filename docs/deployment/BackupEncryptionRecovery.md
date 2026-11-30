# Backup Encryption and Read-Only Recovery Preparation

Date: 30 November 2026. Branch: `ops/backup-recovery-readiness`.
Status: code and synthetic tests prepared; real owner key entry is still pending.
NO production backup, object upload, schedule, restore, commit or push is started.

## Simple Explanation

- The server receives a PUBLIC encryption key: it can lock a backup but cannot
  open it with that key.
- The owner's computer creates the PRIVATE recovery key and protects it with a
  separate passphrase. This private key never goes to the server or chat.
- A new B2 key can only list and read files under the approved bucket/prefix.
  It is encrypted locally to the recovery key, not stored on the production server.
- The B2 master key is needed only during owner-run creation. It is not saved in
  the kit and is never sent over SSH. No account password or 2FA code is requested.

This protects the confidentiality of stored backup files, not a compromised live
application. A server attacker could read live data before encryption, alter future
backups or replace the server's public recipient. The independent trusted kit and
recipient digest are important. Encryption is NOT ransomware-proof retention or a
verified database recovery plan.

## Owner Command

Use the owner's separate, trusted PowerShell terminal. Do not use chat, a shared
terminal, transcript recording or screen sharing. Run only once:

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "C:\Users\mirvaleh.ibrahimli\Desktop\E-Cafe-Backend\deploy\backup\Prepare-BackupRecovery.ps1"
```

1. A new `ECafe-Recovery-<UTC>-<random>` directory is created directly in the
   Windows user profile, outside the repository and normal OneDrive folders.
   Its protected DACL allows only the current user and SYSTEM; children inherit it.
2. Pinned age 1.3.2 tools are downloaded from the official release over verified
   HTTPS. The archive must match the reviewed SHA-256 hash before any executable
   runs. No installer, PATH change, service or sudo is required.
3. age asks for a NEW, long, unique encryption passphrase and confirmation. Do not
   leave it empty (age otherwise offers auto-generation); save your chosen phrase
   in a trusted password manager. This is NOT your B2 account or master key.
4. The script then asks for the B2 master key ID/application key using hidden input.
   Use the master key already saved in the password manager; do not regenerate it.
5. age asks for the encryption passphrase again during recovery checks. Those
   checks open only synthetic test text and the newly created B2 recovery credential,
   not production database data.
6. Report ONLY the fixed final result in chat. Do not send the kit files, private
   keys, passwords, or screenshots of the prompts.

The trusted endpoint still matters: privileged malware, OS logging, process dumps,
debuggers and a compromised user account may read memory. Hidden prompts and ACLs
do not protect against a fully compromised computer or administrator.

## Exact Artifacts and Boundaries

Local private directory:

| Artifact | Purpose |
| --- | --- |
| `recovery-identity.age` | Passphrase-encrypted native age post-quantum hybrid identity (ML-KEM-768 + X25519); plaintext private key is never written by the scripts |
| `recipient.txt` | Public recipient matching that identity |
| `b2-read-credentials.age` | New read-only B2 key encrypted to that recipient; no plaintext JSON credential file is written |
| `ready.json` | Nonsecret result, recipient digest, policy, expiry and explicit incomplete recovery/offline-copy flags |
| `age-1.3.2/` | Pinned tools and verified release archive, retained for independent recovery |

On the production server, only after successful owner-run setup:

- `/home/deploy/.config/ecafe-backup/encryption.json`: mode 0600, public recipient
  and tool/digest metadata only. Parent remains 0700.
- `/home/deploy/.config/ecafe-backup/age-1.3.2/`: private 0700 directory; pinned
  archive 0600 and executable files 0700. No application service is restarted.
- The existing `upload.json` and its `writeFiles` policy are not changed.
- No recovery identity, decryption passphrase, master credential or read-only B2
  credential is installed on the server.

The new read-only policy is EXACTLY `listFiles` + `readFiles`, one bucket
`ecafe-backups-2026-1130`, bucket ID `352603df1a152ac6ae220c11`, prefix `ecafe/`,
endpoint `https://s3.us-east-005.backblazeb2.com`, with a 90-day expiry. It cannot
upload, delete versions, administer keys or change bucket security. Its authority
is checked against B2's authorization response, not inferred from the web UI label.
The master account must match the deployed upload key's B2 account.

There are no backup objects yet, so an actual production object download/restore
is NOT claimed. A separate read key is useful only together with the private
decryption identity; losing either recovery material or its passphrase prevents
recovery until replaced through the appropriate owner process.

## Recovery Material Custody

After successful setup, copy the whole recovery directory to a separately secured
offline device or independent encrypted storage. Keep the passphrase separately in
the password manager, not in a text file beside the kit. Do not upload the kit into
the backup server or assume a copy on the same PC is independent recovery.

The script does not silently copy private material to another provider/device and
records `offline_copy_verified=false`. Offline copy and opening the copied kit must
be explicitly tested before enabling production jobs. Do not delete the only kit
or old private identities when rotating keys; older backups may still require them.
The B2 read and upload keys expire separately; renew them before expiry. Native age
identities do not acquire the B2 key's 90-day expiration.

Do not run `age --decrypt b2-read-credentials.age` to stdout: that would display the
credential. Future recovery tooling must consume decrypted credentials in memory
and redact errors, just as the setup helper does.

## Failure and Retry Rules

- Existing kit credentials and server encryption configuration are never overwritten.
- Before B2 creation, the local identity must successfully open a synthetic probe.
- After creation, the read key is saved encrypted, reopened, and re-authorized.
- Server encryption is tested by returning only encrypted synthetic text, which
  the owner process must decrypt successfully before reporting ready.
- A failure may leave an encrypted kit or an already created read key. No key or
  recovery artifact is automatically deleted on ambiguous network results.
- Report only the displayed phase; do not blindly rerun the wrapper (which creates
  a different identity) or delete artifacts. Reconcile the existing kit/key/config
  before any retry. No failure path starts a production backup.
- A failed streaming encryption removes the temporary ciphertext and does not
  publish a completed file. Existing output files are never overwritten.

## Verification Performed

- Final Python suite: 54 passed on Linux; Windows passed 39, with the 15 actual
  POSIX permission cases skipped on Windows and instead passed on Linux.
- Real age PQ encryption/decryption on Windows and Linux using synthetic keys/data.
- Corrupt/truncated ciphertext and wrong/private-missing identities are rejected.
- Randomized ciphertext, streaming file encryption, failure cleanup and no-overwrite.
- Read/upload capability separation, wrong account/policy rejection and secret-redacted
  results; cloud writes in tests are mocked.
- Windows PowerShell 5.1 private-directory ACL and wrapper checks: 17 passed.
- Existing credential-entry and rotation PowerShell checks still pass (21 + 12).
- Windows interactive passphrase-encrypted identity round trip passed using ONLY a
  temporary synthetic identity and synthetic passphrase. No production key generated.
- Linux-encrypted synthetic probe opened on Windows; private test identity stayed
  local. Server configuration used a temporary test home and was automatically removed.

The backend application code and its NuGet dependencies are unchanged. These checks
do not establish PostgreSQL/MinIO consistency, production decryption, independent
offsite retrieval, immutable retention, RPO/RTO, alerting or a working schedule.

## Pinned Release Digests

Reviewed against the official GitHub release API on 30 November 2026:

```text
age-v1.3.2-windows-amd64.zip
f48d8f8f9ebe903ab5027ed067652f2cc1db94bc206976430133b905dcd8e8c7
age-v1.3.2-linux-amd64.tar.gz
cbe24006683f8eb669266162894b9a522a1af52f2665fbc63a4bb032ed26ac10
```

Digest pinning verifies the exact reviewed release artifact; it is not a claim of
independent reproducible-build verification or immunity to upstream compromise.
Windows/Linux amd64 are the supported setup platforms; other platforms fail closed.

References:
- https://github.com/FiloSottile/age/releases/tag/v1.3.2
- https://github.com/FiloSottile/age/blob/v1.3.2/doc/age.1.ronn
- https://github.com/FiloSottile/age/blob/v1.3.2/doc/age-keygen.1.ronn
- https://www.backblaze.com/apidocs/b2-create-key
- https://www.backblaze.com/apidocs/b2-authorize-account
