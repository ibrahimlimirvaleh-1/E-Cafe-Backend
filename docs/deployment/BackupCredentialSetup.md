# Backup Upload Credential Handoff

## Current Stage

The owner reports that account 2FA is enabled and has created a B2 application key
for the private, encrypted bucket `ecafe-backups-2026-1130`, prefix `ecafe/`, using
the web-console Write Only profile and a 90-day lifetime. The observed endpoint is
`https://s3.us-east-005.backblazeb2.com`.

The read-only API audit on 2026-11-30 confirmed this bucket/prefix/endpoint,
0600/0700 permissions and expiration at 2027-02-28 10:55:53 UTC. However, the
console's Write Only profile also granted `deleteFiles`, `writeBucketEncryption`
and additional capabilities. It is NOT accepted as the production upload key.
It was not used for any backup or upload. Subsequently, the owner ran the rotation:
the old key was revoked according to the successful script receipt, and a separate
read-only server/API check confirmed the new stored key has EXACTLY `writeFiles`,
the correct destination and 0600/0700 permissions. Its expiry is
2027-02-28 11:33:30 UTC. Upload-key rotation is now verified; no backup was started.

These are setup observations, not proof of working offsite backups. In particular,
client-side backup encryption, scheduling, retention and restoration have not been
configured. A read/restore credential must be handled separately; do not broaden
the upload key to master-account access just to make a failing test pass.

## Manual Entry on the Owner's Computer

Run the following from a separate, trusted PowerShell window on the owner's
Windows computer, not from chat, a recorded debugging session or a shared tool
terminal. Do not put key values in the command or substitute them into a script.

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "C:\Users\mirvaleh.ibrahimli\Desktop\E-Cafe-Backend\deploy\backup\Set-BackupUploadCredentials.ps1"
```

The execution-policy option applies only to this process, not to the machine's
persistent policy. The locally generated script prompts for `keyID` and
`applicationKey` using `Read-Host -AsSecureString`. They are converted to a bounded
JSON record only in process memory and sent over SSH stdin. The SSH command line
contains installer code but never either credential. Script-managed local
credential files are not created. This is not a claim to protect credentials from
an already compromised endpoint or privileged OS/debug/transcript recording.

The existing `ecafe_github_actions` SSH identity is used by file path; its content
is not read or printed. Strict existing host-key verification is mandatory. The
script cannot accept a newly observed host key automatically and cannot change
known_hosts. It does not request or need a sudo password.

## Server Result

The receiver creates only:

```text
/home/deploy/.config/ecafe-backup/              mode 0700
/home/deploy/.config/ecafe-backup/upload.json   mode 0600
```

The parent must be owned by the current account and not writable by another
group/user. Existing files are never overwritten, symlinks are rejected, and
existing unsafe directory permissions are not silently changed. Partial new
credential files are removed on a failed write. The credential data remains
plaintext inside this restricted file, so normal host/SSH/OS controls still matter.

The success receipt contains only status/mode flags and `backup_started=false`.
The actual key is never echoed. The stored record explicitly marks capability
verification as pending; storing a key does not validate its authority or start
network activity, an upload, a scheduler or a restore.

If the script fails or reports an existing file, do not paste the JSON, either key,
or terminal screenshots into chat. Report only that installation failed. Any
replacement or rotation needs a deliberate, separately reviewed operation.

## Verification of the Handoff Code

- 17 Python cases passed on Linux using synthetic credentials in automatically
  cleaned `/tmp/ecafe-credential-test-*` directories. Production config directories,
  the database, object storage and real keys were not used.
- 21 Windows PowerShell 5.1 checks passed without a network call.
- A Windows PowerShell 5.1 / real SSH stdin compatibility probe sent only an invalid
  synthetic record; the receiver rejected it before filesystem mutation.
- Windows-local Python validation passed; POSIX filesystem cases were deliberately
  skipped there and were instead run on Linux. Repeat runs are not distinct cases.

The receiver refuses incorrect destinations and malformed input, but accepted
syntax is not B2 authentication. Next, privately verify the installed key's real
allowed bucket/prefix/capabilities and expiry, and agree the backup frequency,
retention, encryption-key custody and isolated recovery-test plan. Use separate
synthetic probe objects before moving production data.

The owner has installed the initial credential using the manual prompt; the agent
has audited only its permissions. No backup, application runtime, deployment,
commit or push was started.

## Replace the Broad Console Key

Do not rerun the initial installer: it deliberately refuses to overwrite files.
The separate rotation script performs the reviewed replacement:

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "C:\Users\mirvaleh.ibrahimli\Desktop\E-Cafe-Backend\deploy\backup\Rotate-BackupUploadKey.ps1"
```

Run in the owner's private terminal only. It finds the installed Codex Python
runtime; alternatively pass an explicit absolute `-PythonPath` to a trusted
Python 3 installation. No packages are downloaded or installed. A compromised
computer, debug agent, process dump or privileged OS logger can still read process
memory. Secure prompts do not protect against those threats.

The prompts require a B2 administrative key with `writeKeys` and `deleteKeys`
(normally the owner's master application key), NOT the current Write Only key.
Find the master key in B2 Application Keys. Never paste it in chat, pass it as a
command argument, save it in this repo or send a screenshot. If it is already in
your password manager, use that copy. Generating a NEW master key invalidates the
previous master key and can break other integrations: do not do that blindly.
The B2 account login password and 2FA code are NOT requested by these scripts.

1. The local process privately inspects the existing server record and verifies
   its B2 account and exact destination. SSH host-key checks remain mandatory.
2. The administrative key is sent over verified HTTPS directly from the OWNER'S
   COMPUTER to B2. It never goes to the server. Its account must match the old key.
3. `b2_create_key` v4 creates a 90-day key with EXACTLY `writeFiles`, bucket ID
   `352603df1a152ac6ae220c11`, and prefix `ecafe/`. Both the local process and
   server independently authorize it and verify the returned policy, endpoint and
   expiry. No data upload or destructive permission test is performed.
4. The server uses a private lock, compares the old file digest and writes a
   flushed 0600 temporary file in the same directory before atomic replacement.
   Symlinks, unsafe permissions, stale concurrent writes and wrong scopes fail
   closed. Failed pre-replacement operations preserve the old credential.
5. Only after confirmed installation does the local process delete the OLD
   application key, never the master key, then check the new key again. The
   owner's terminal shows only a fixed status, policy and parsed expiry date.

No local credential file is created by the rotation script. The server retains
only the upload key as plaintext in the existing restricted file, plus a 0600
`rotation.lock`; the directory remains 0700. An administrator/root compromise can
still read it. No other application configuration is changed.

On timeout or ambiguous remote results, the script does NOT blindly revoke the
new key: it might already be installed. It reports a fixed phase instead of
success, and does not automatically retry. Report ONLY that phase in chat.
Creation may have succeeded even if its HTTP response was lost. A generated
`ecafe-backup-upload-<UTC>-<suffix>` key may need manual reconciliation in B2;
do not delete keys by guessing. If old-key deletion fails, installation can be
complete while the old key remains active; that is NOT reported as full success.

`writeFiles` has no read, permanent version-delete, key administration, bucket
encryption/retention administration or bypass capability. It can still upload
new versions/hide file names under its prefix; it is NOT immutable storage.
Object Lock, retention, budgets and independent recovery credentials remain
separate tasks. Do not claim ransomware-proof backups from this key policy alone.

Automated rotation tests use synthetic credentials only: 17 cases passed on
Linux, including actual POSIX filesystem behavior. Windows Python passed the
11 platform-independent cases (six filesystem cases deliberately skipped).
The PowerShell 5.1 rotation wrapper passed 12 checks without prompting or network
calls; the original entry wrapper still passes its 21 checks. The new rotation
module's real Windows-to-SSH read-only preflight also passed, including private
server-record and B2 authorization inspection; its private response was not
printed. That probe did not create, replace or revoke any key.
The owner has since completed live rotation as recorded above. No backup starts,
even on successful rotation. Encryption/read-only recovery material is a separate
owner-run step described in [BackupEncryptionRecovery.md](BackupEncryptionRecovery.md).

Official policy references:
- https://www.backblaze.com/apidocs/b2-create-key
- https://www.backblaze.com/apidocs/b2-authorize-account
- https://www.backblaze.com/apidocs/b2-delete-key
