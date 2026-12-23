"""Windows owner konsolunda age sorğusunu görünən edir; secret stdout həmişə private pipe-da qalır."""
from contextlib import contextmanager
import os
import subprocess
import sys

import backup_crypto as crypto


def owner_mode():
    """Yalnız explicit lokal proses flag-i və Windows konsolu interaktiv rejimi aktiv edir."""
    return sys.platform=='win32' and os.environ.get('ECAFE_RECOVERY_INTERACTIVE')=='1'


@contextmanager
def stderr_sink(default):
    """Yalnız yazma üçün CONOUT$ açır; prompt audit pipe/loguna və input agentə ötürülmür."""
    if not owner_mode():
        yield default
        return
    try:
        console=open('CONOUT$','wb',buffering=0)
    except OSError:
        raise ValueError('private_owner_console_required') from None
    try:
        yield console
    finally:
        console.close()


def decrypt_credential(age, identity, ciphertext):
    """Eyni age CLI ilə decrypt edir; parolu age özü gizli oxuyur, credential stdout yalnız yaddaşda qalır."""
    if not owner_mode():
        return crypto.decrypt_local(age,identity,ciphertext)
    with stderr_sink(subprocess.PIPE) as errors:
        result=subprocess.run([str(age),'--decrypt','--identity',str(identity)],input=ciphertext,
                              stdout=subprocess.PIPE,stderr=errors,timeout=300,check=False)
    if result.returncode:raise ValueError('crypto_operation_failed')
    return result.stdout
