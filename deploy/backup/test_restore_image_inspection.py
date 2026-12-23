"""Image metadata retry-si yalnız əvvəlcədən təsdiqlənmiş digest və explicit pull sərhədində işləyir."""
import json
import unittest
from unittest.mock import patch
import restore_local as subject


class ImageInspectionTests(unittest.TestCase):
    def setUp(self):
        """Canlı Docker olmadan yalnız metadata fixture-i yaradır."""
        self.docker=object.__new__(subject.Docker)
        self.data=json.dumps([{'Id':'sha256:'+'a'*64,'Os':'linux','Architecture':'amd64'}]).encode()

    def test_transient_lookup_is_retried_without_pull(self):
        """Keçici lookup xətası image seçimini və target-i dəyişmir."""
        with patch.object(self.docker,'call',side_effect=[ValueError('local_docker_command_failed'),self.data]) as call,patch.object(subject.time,'sleep'):
            self.assertEqual('sha256:'+'a'*64,self.docker.image(subject.POSTGRES_IMAGE))
        self.assertEqual(2,call.call_count)
        self.assertTrue(all(item.args[0]==['image','inspect',subject.POSTGRES_IMAGE] for item in call.call_args_list))

    def test_missing_image_fails_closed_without_explicit_pull(self):
        """Retry sayı məhduddur; default rejim heç bir registry sorğusu etmir."""
        with patch.object(self.docker,'call',side_effect=ValueError('local_docker_command_failed')) as call,patch.object(subject.time,'sleep'):
            with self.assertRaisesRegex(ValueError,'approved_image_not_cached'):self.docker.image(subject.POSTGRES_IMAGE)
        self.assertEqual(4,call.call_count)

    def test_explicit_pull_uses_only_the_same_approved_reference(self):
        """Yalnız explicit opt-in-də eyni immutable digest alınır, tag və mirror fallback yoxdur."""
        with patch.object(self.docker,'call',side_effect=[ValueError('missing')]*4+[b'',self.data]) as call,patch.object(subject.time,'sleep'):
            self.docker.image(subject.POSTGRES_IMAGE,True)
        self.assertEqual(['pull',subject.POSTGRES_IMAGE],call.call_args_list[4].args[0])
        with self.assertRaisesRegex(ValueError,'unapproved_image'):self.docker.image('postgres:latest',True)


if __name__=='__main__':unittest.main()
