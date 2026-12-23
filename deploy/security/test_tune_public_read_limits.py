"""Public read tuning-in yalnız icazəli ayarlara toxunmasını yoxlayır; canlı servis yoxdur."""
import copy
import unittest
import tune_public_read_limits as subject


class PublicReadPlanTests(unittest.TestCase):
    def setUp(self):
        """Auth, biznes, storage və digər xidmət sahələri olan sintetik model yaradır."""
        self.model = {'services': {'api': {'image':'fixed-api', 'environment':{'Authentication__Mfa__RequireForSuperAdmins':'true',
            'RateLimiting__AuthLogin__PermitLimit':'5','Business__Invariant':'preserved'}, 'volumes':['keys:/keys'], 'ports':[]},
            'postgres':{'image':'fixed-pg','volumes':['data:/data']}, 'redis':{'image':'fixed-redis'}}}

    def test_only_three_public_read_fields_change(self):
        """İctimai oxuma büdcəsi artır, digər qoruma və biznes ayarları exact qalır."""
        before = copy.deepcopy(self.model)
        after = subject.plan(self.model)
        self.assertEqual(before,self.model)
        self.assertEqual(subject.protected_effective(before),subject.protected_effective(after))
        self.assertEqual('300',after['services']['api']['environment']['RateLimiting__PublicRead__PermitLimit'])
        self.assertEqual('300',after['services']['api']['environment']['RateLimiting__PublicRead__AggregateIpPermitLimit'])
        self.assertEqual('60',after['services']['api']['environment']['RateLimiting__PublicRead__WindowSeconds'])

    def test_conflicting_case_alias_is_rejected(self):
        """Aynı setting-in başqa hərf registri səssiz ikili ayar yaratmır."""
        self.model['services']['api']['environment']['ratelimiting__publicread__permitlimit']='60'
        with self.assertRaisesRegex(ValueError,'duplicate'):
            subject.plan(self.model)

    def test_nonmapping_or_missing_api_is_rejected(self):
        """Gözlənilməyən runtime modeli üzərində təxminlə dəyişiklik edilmir."""
        for value in ({'services':{}},{'services':{'api':{'environment':['X=Y']}}}):
            with self.subTest(value=value), self.assertRaises(ValueError):
                subject.plan(value)

    def test_protected_comparison_detects_other_changes(self):
        """Limitdən başqa image, volume və auth drift-i mütləq görünür."""
        for field,value in [('image','other'),('volumes',['other:/data']),('ports',['8080:8080'])]:
            after = subject.plan(self.model); after['services']['api'][field]=value
            self.assertNotEqual(subject.protected_effective(self.model),subject.protected_effective(after))
        after = subject.plan(self.model); after['services']['api']['environment']['RateLimiting__AuthLogin__PermitLimit']='999'
        self.assertNotEqual(subject.protected_effective(self.model),subject.protected_effective(after))


if __name__ == '__main__':
    unittest.main()
