"""Yeni recovery nəslinin etibar və private-fayl sərhədləri; real key/arxiv yoxdur."""
import json
import os
from pathlib import Path
import tempfile
import unittest
import recovery_generation as subject


def fixture():
    """Yalnız sintetik public fingerprint-lərlə etibarlı operator manifesti yaradır."""
    return {'version':1,'generation_id':'20261221T083423Z-abcdef','recipient_sha256':'b'*64,
        'previous_recipient_sha256':'a'*64,'verified_local_at_utc':'2026-12-21T08:00:00+00:00',
        'activated_at_utc':'2026-12-21T09:00:00+00:00'}


class GenerationTests(unittest.TestCase):
    def test_missing_profile_keeps_legacy_pin(self):
        """Heç bir rotasiya aktivləşdirilməyibsə əvvəlki pin olduğu kimi qalır."""
        with tempfile.TemporaryDirectory() as directory:
            self.assertEqual('a'*64,subject.active_digest(Path(directory),'a'*64))

    def test_private_approved_profile_selects_new_pin(self):
        """Yalnız owner-only trust manifesti yeni public fingerprint-i seçir."""
        with tempfile.TemporaryDirectory() as directory:
            path=Path(directory)/'recovery-generation.json';path.write_text(json.dumps(fixture()));path.chmod(0o600)
            self.assertEqual('b'*64,subject.active_digest(Path(directory),'a'*64))

    def test_malformed_profile_never_falls_back(self):
        """Zədələnmiş manifest köhnə açara səssiz dönüş yaratmır."""
        with tempfile.TemporaryDirectory() as directory:
            path=Path(directory)/'recovery-generation.json';path.write_text('{}');path.chmod(0o600)
            with self.assertRaises(ValueError):subject.active_digest(Path(directory),'a'*64)

    def test_schema_and_time_guards(self):
        """Özünü təsdiqləyən, vaxtsız, naməlum və eyni açarlı qeyd rədd olunur."""
        for key,value in [('version',True),('generation_id','../escape'),('recipient_sha256','a'*64),
                          ('previous_recipient_sha256','invalid'),('verified_local_at_utc','2026-12-21T10:00:00+00:00'),
                          ('activated_at_utc','2026-12-21T09:00:00')]:
            with self.subTest(key=key),self.assertRaises(ValueError):subject.validate({**fixture(),key:value})
        with self.assertRaises(ValueError):subject.validate({**fixture(),'private_key':'synthetic'})

    @unittest.skipUnless(os.name=='posix','POSIX permission check')
    def test_group_readable_manifest_is_rejected(self):
        """Daha geniş permission-lu trust qeydinin üzərində işlənmir."""
        with tempfile.TemporaryDirectory() as directory:
            path=Path(directory)/'recovery-generation.json';path.write_text(json.dumps(fixture()));path.chmod(0o640)
            with self.assertRaises(ValueError):subject.active_digest(Path(directory),'a'*64)


if __name__=='__main__':unittest.main()
