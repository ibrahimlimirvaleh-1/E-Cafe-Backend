# First Encrypted Offsite Backup

Status: uploaded; independent download/decryption and production-data restore NOT yet tested.
Explicit owner approval covered the database, MinIO files, APKs, Data Protection
keys and live server configuration, encrypted to the approved B2 destination.
No commit or push was authorized or performed.

## Receipt

| Field | Value |
| --- | --- |
| Run | `20261130T123845Z-18554ffe` |
| Started | 30 November 2026, 16:38:45 Asia/Baku (12:38:45 UTC) |
| Uploaded | 30 November 2026, 16:39:44 Asia/Baku (12:39:44 UTC) |
| Bucket | `ecafe-backups-2026-1130` |
| Object | `ecafe/manual/20261130T123845Z-18554ffe/backup.tar.gz.age` |
| Encrypted size | 444,049,794 bytes (about 444 MB / 423.48 MiB) |
| SHA-256 | `567626e226c1640c6c78ab75972d6a5ca59833cfee20b3ad1d6f447a9af65780` |
| SHA-1 transport check | `4290ca41058ac0026965ab7aad79f92612c2e23d` |
| Public recipient digest | `3d373d60f448646259e72165d9099fbec69b2816844d964dc5e372d3ed5db87a` |

The native B2 upload returned a successful receipt with the expected bucket,
object name, byte length and SHA-1. A SHA-256 was also calculated locally and sent
as metadata. This is upload acknowledgement and transport validation, NOT an
independent download checksum or successful recovery test.

The full nonsecret receipt (including B2 file ID for version-specific recovery) is
at `/home/deploy/.config/ecafe-backup/runs/20261130T123845Z-18554ffe/receipt.json`.
The encrypted archive remains alongside it as `backup.tar.gz.age`, mode 0600,
in private directories. No retention deletion was performed.

## Included

- PostgreSQL 17 custom-format dump, using an exported repeatable-read snapshot.
  `pg_restore --list` successfully parsed the archive and found table data.
- The same snapshot's 65 active file references were all covered by 65 MinIO
  objects, obtained through the S3 SDK with conditional ETag checks.
- Original object keys, content types, metadata and file hashes are inside the
  encrypted archive, not exposed as B2 object metadata.
- PostgreSQL role definitions, including secret-bearing role information.
- One Data Protection key file, copied from its existing container mount.
- Thirteen private-release files, including APK/release artifacts.
- Current `api.env`, Compose/override, Caddy and frontend Nginx configuration.
- Effective Docker runtime metadata/environment for the six live services,
  including operational secrets, and Redis ACL configuration.
- An internal manifest of component sizes and SHA-256 hashes.

No live PostgreSQL or MinIO data volume was copied as a purported consistent
physical backup. Database/files were captured online: deletes/changes that prevent
covering required objects cause failure rather than a false complete result.
This is not a globally atomic VM snapshot. Release/config/key files are collected
after the database snapshot; no deployment or configuration change should overlap
future production backup windows without a separate consistency design.

## Safety and Exclusions

- Only age-encrypted ciphertext left the server for B2. The staging directory and
  all temporary plaintext artifacts were removed before the upload started.
- The B2 master key, owner's private recovery identity and read-only recovery key
  were NOT included. They were never placed on the production server.
- Server upload access remains narrowly scoped `writeFiles`; no read/delete/admin
  permissions were added for this operation.
- API, PostgreSQL, MinIO, Redis, Caddy and frontend remained running. No restart,
  schedule or business-data modification was performed.
- Post-upload API `/health/ready` returned HTTP 200 when checked from inside the
  existing API container. Host-loopback port 8080 was not reachable, so it was not
  used as evidence of API failure or to change networking.
- Redis transient data, Docker images, host operating system and Caddy certificate
  volumes are not included. This is not a bare-metal machine backup; images/build
  provenance and TLS reissuance are separate recovery requirements.
- Immutable retention/Object Lock, automated scheduling, alerting, RPO/RTO and
  provider/root-only backup inventory are still unverified or unconfigured.
- The owner clarified that recovery materials remain on the computer/Desktop;
  an independently held USB copy is NOT verified. Keep the passphrase separately.

## First Attempt and Tests

An earlier attempt `20261130T123706Z-9011d011` stopped before encryption/upload
because Redis ACL was mounted as `/etc/redis-acl` rather than an individual `.acl`
file. Its private plaintext staging was verified removed, and no encrypted archive
or B2 upload was created by that attempt.

The helper now recognizes the narrow directory mount and individual ACL-file mount,
rejecting ambiguous mounts or expansion into the Redis data volume. Seven targeted
backup guard tests pass on Windows, including the new mount-scope case; six initial
guard tests and the live read-only snapshot probe had passed on Linux before this
small mount-detection correction. Existing crypto/credential suites passed earlier.

## Next Acceptance Test

Using the owner's encrypted recovery kit in their trusted terminal:
1. Independently download the exact B2 file version with the read-only credential.
2. Compare encrypted byte length and SHA-256 with this receipt.
3. Decrypt locally without printing secrets and validate all internal manifest hashes.
4. Restore into isolated PostgreSQL 17 / MinIO test resources with no application,
   payment, email or push workers; never restore over production resources.
5. Test the independently copied recovery material and then agree a schedule,
   retention, monitoring and renewal before enabling recurring jobs.

Do not report `readback_verified` or `restore_verified` as true until those checks
actually pass. Both remain false in this run's receipt.
