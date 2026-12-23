"""Legacy pin-i qoruyur; yalnız private operator manifesti yeni recovery nəslini aktiv edə bilər."""
from datetime import datetime, timezone
import json
import os
from pathlib import Path
import re
import stat

FIELDS={'version','generation_id','recipient_sha256','previous_recipient_sha256','verified_local_at_utc','activated_at_utc'}


def validate(value):
    """Arxivdən gələn dəyəri yox, dəqiq sxemli və vaxtlı operator etibar qeydini təsdiqləyir."""
    if not isinstance(value,dict) or set(value)!=FIELDS or type(value.get('version')) is not int or value['version']!=1:
        raise ValueError('invalid_recovery_generation')
    if not isinstance(value['generation_id'],str) or not re.fullmatch(r'[0-9]{8}T[0-9]{6}Z-[0-9a-f]{6,8}',value['generation_id']):
        raise ValueError('invalid_recovery_generation')
    for key in ['recipient_sha256','previous_recipient_sha256']:
        if not isinstance(value[key],str) or not re.fullmatch('[0-9a-f]{64}',value[key]):
            raise ValueError('invalid_recovery_generation')
    if value['recipient_sha256']==value['previous_recipient_sha256']:
        raise ValueError('generation_did_not_change')
    timestamps=[]
    for key in ['verified_local_at_utc','activated_at_utc']:
        parsed=datetime.fromisoformat(value[key])
        if parsed.tzinfo is None:raise ValueError('generation_timezone_required')
        timestamps.append(parsed)
    if timestamps[0]>timestamps[1]:raise ValueError('generation_not_locally_verified')
    return value


def active_digest(root, legacy_digest):
    """Yeni private manifest yoxdursa legacy pin-i saxlayır; zədələnmiş manifesti fallback etmir."""
    path=Path(root)/'recovery-generation.json'
    if not path.exists() and not path.is_symlink():return legacy_digest
    fd=os.open(path,os.O_RDONLY|getattr(os,'O_NOFOLLOW',0))
    with os.fdopen(fd,'rb') as stream:
        info=os.fstat(stream.fileno())
        if not stat.S_ISREG(info.st_mode) or info.st_nlink!=1 or path.is_symlink():raise ValueError('unsafe_generation_file')
        if os.name=='posix' and (info.st_uid!=os.geteuid() or stat.S_IMODE(info.st_mode)!=0o600):raise ValueError('unsafe_generation_permissions')
        raw=stream.read(8193)
    if len(raw)>8192:raise ValueError('oversized_generation')
    value=validate(json.loads(raw))
    return value['recipient_sha256']
