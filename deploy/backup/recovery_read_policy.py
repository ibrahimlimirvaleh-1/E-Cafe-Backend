"""Yalnız iki məlum B2 oxuma profilini dəqiq bucket/prefix və müddət sərhədində qəbul edir."""
import rotate_upload_key as b2

PROFILES = {
    'native-minimal-v1': ['listFiles','readFiles'],
    'web-read-only-v1': ['readBucketEncryption','readBuckets','listFiles','readBucketLifecycleRules',
                         'readBucketNotifications','readBucketLogging','readFiles','readBucketReplications',
                         'listBuckets','shareFiles']}


def verify(auth, policy=None):
    """Yeni geniş profil uydurmur; yalnız minimal və faktiki UI Read Only siyahısı exact uyğun ola bilər."""
    actual = auth.get('apiInfo',{}).get('storageApi',{}).get('allowed',{}).get('capabilities',[])
    if policy is None:
        policy = next((name for name,caps in PROFILES.items() if set(actual)==set(caps) and len(actual)==len(caps)),None)
    if policy not in PROFILES:
        raise ValueError('unapproved_read_profile')
    account = b2.verify_storage_authority(auth,PROFILES[policy])
    return account,policy,list(PROFILES[policy])
