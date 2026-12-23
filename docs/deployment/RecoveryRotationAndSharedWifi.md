# Recovery nəslinin dəyişdirilməsi və ortaq Wi-Fi büdcəsi

Bu paket yalnız backup/restore operator alətlərini və ictimai GET sorğularının runtime büdcəsini əhatə edir. Tətbiqin ödəniş/kassa kodu, bank çağırışları və biznes yazma qaydaları dəyişmir.

## Niyə recovery nəsli var?

Backup şifrələmə parolu itiriləndə yeni parol köhnə arxivi açmır. Ona görə ayrıca yeni kimlik yaradılır, onun açılması sahibi tərəfindən gizli terminalda yoxlanır və serverə yalnız public recipient verilir. Əvvəlki kimlik və arxivlər bu əməliyyatda silinmir; adi retention qaydası ayrıca qalır.

`recovery-generation.json` owner-only operator etibar qeydidir. O yoxdursa əvvəlki legacy fingerprint qalır. Qeyd varsa yeni fingerprint yalnız onun dəqiq sxemindən götürülür; zədələnmiş qeyd legacy açara səssiz fallback yaratmır. Public recipient və manifest **eyni backup kilidi altında** oxunur. Bu, rotasiya zamanı backup-un yarısı köhnə, yarısı yeni ayarla hazırlanmasının qarşısını alır.

`rotate_recovery_generation.py` əvvəl schedule, sonra backup kilidini alır. Cari fingerprint operatorun gözlədiyi əvvəlki dəyərlə uyğun olmalıdır. Private rollback qovluğunda köhnə public konfiqurasiya və crontab saxlanır. Yalnız idarə olunan gündəlik backup cron bloku yeni hash-li runtime-a keçirilir; diskguard və əlaqəsiz cron hissələri qorunur. Fayllararası keçid DB transaction-ı deyil: qəfil proses/host itkisi olarsa uyğunsuzluq backup-u dayandırır, təsdiqlənməmiş açara səssiz yazma etmir. Xarici config drift-i varsa rollback həmin dəyişikliyi özbaşına əvəz etmir.

Yeni source runtime `.local/lib/ecafe-backup/<hash>` altında saxlanır; backend deploy qovluğunun dəyişməsi cron kodunu silmir. Aktivləşdirmə tətbiqi və DB-ni restart etmir. Operatorda `plan`, `apply` və ayrıca `backup` mərhələləri var. Nəticəsi qeyri-müəyyən əməliyyatı kor-koranə təkrarlamaq olmaz; əvvəl active manifest/cron/receipt yoxlanmalıdır.

## Yeni oxuma açarı necə qorunur?

`protect_recovery_read_key.py` keyID/applicationKey cütünü yalnız sahibin gizli terminalından stdin vasitəsilə alır. Key komanda arqumentinə, env-ə və loga yazılmır. Diskdə yalnız `b2-read-credentials.age` kimi şifrəli saxlanır. Sonra yeni recovery parolu ilə yenidən açılıb B2 səlahiyyəti yoxlanmadan `ready.json` yaranmır. Private identity və B2 oxuma açarı serverə ötürülmür.

`recovery_read_policy.py` yalnız iki dəqiq profil tanıyır: native minimal `listFiles/readFiles` və yoxlama zamanı Backblaze UI-nin verdiyi `Read Only` profili. UI profilində əlavə seçilmiş-bucket metadata oxunuşları və `shareFiles` var; sonuncu download üçün oxuma icazəsi yaratmağa imkan verir. Naməlum əlavə capability, yazma/silmə/admin icazəsi, başqa bucket, başqa prefix və uyğun olmayan müddət rədd olunur. Əvvəlki `rotate_upload_key.verify_storage_authority` müqaviləsinin exact iki-icazəli native davranışı saxlanır. Provayder istinadı: [Backblaze application key capabilities](https://www.backblaze.com/docs/cloud-storage-application-key-capabilities), 21 dekabr 2026-da yoxlanıb.

## Restore niyə ayrıca recipient pin-i tələb edir?

Arxiv özünü təsdiqləyə bilməz. Yeni backup üçün əvvəlcə etibarlı kanaldan dəqiq receipt və onun SHA-256 pin-i alınır. Yeni recipient fingerprint-i ayrıca yoxlanmış lokal recovery dəstindən verilir. Yeni recipient ilə receipt/hash olmadan default legacy backup seçimi açılmır. `--recipient-sha256` və PowerShell `-RecipientSha256` bu ayrıca operator etibar parametridir; endirilmiş arxivdən avtomatik çıxarılmır.

Readback yalnız təsdiqlənmiş B2 file ID-ni sertifikat yoxlamalı HTTPS ilə endirir; redirect/proxy və başqa destination qəbul edilmir. Ölçü, SHA-1/SHA-256 və provider header-ləri uyğun olmalıdır. Bərpa yalnız təzə etiketlənmiş, şəbəkəsiz, portsuz, resursları məhdud PostgreSQL/MinIO konteynerlərinə edilir. Tətbiq, worker, SMTP, push və bank prosesləri başladılmır. Scope DB/fayl bərpasıdır; tam host və bütün biznes axınlarının bərpası deyil. Təmizlik yalnız drill-in ownership label/ID-ləri yoxlanan resurslarına aiddir və forensic secure erase iddiası deyil.

Windows owner terminalında `ECAFE_RECOVERY_INTERACTIVE=1` yalnız həmin proses üçün qoyulduqda `recovery_console.py` age-in prompt/stderr çıxışını **yalnız yazma üçün açılan CONOUT$** vasitəsilə sahibə göstərir. Decrypted stdout yenə private pipe-da qalır. Parolu age özü gizli oxuyur; adapter password input-u oxumur. Default headless/server davranışı dəyişmir; owner rejimində konsol yoxdursa gizli prompt ilə gözləmək əvəzinə fixed xəta verilir.

Lokal image metadata-sı üçün eyni immutable referansa maksimum dörd read cəhdi edilir. Pull yalnız explicit opt-in ilə və əvvəlcədən təsdiqlənmiş PostgreSQL/MinIO digest-lərinə mümkündür. Başqa tag, mirror, remote context və image versiyası fallback-i yoxdur. `prepare_recovery_images.py --pull` həmin dar hazırlıq yolunu ayrıca təqdim edir.

## Ortaq Wi-Fi üçün nə dəyişir?

30 istifadəçi bir səhifə üçün üç public API oxunuşu göndərsə, eyni real IP-dən 90 sorğu yaranır. Əvvəlki 60/dəqiqə büdcəsi bu ssenaridə 30 sorğunu rədd edirdi. `tune_public_read_limits.py` yalnız üç API runtime ayarını tətbiq edir:

```text
RateLimiting__PublicRead__PermitLimit=300
RateLimiting__PublicRead__AggregateIpPermitLimit=300
RateLimiting__PublicRead__WindowSeconds=60
```

Bu, həm PublicRead policy büdcəsini, həm aggregate IP sərhədini 300 edir; authenticated public istifadəçinin oxuma policy limiti də bu rəqəmdir. Login, refresh, upload, payment və digər write policy-ləri bu utilitin dəyişiklik sərhədinə daxil deyil. Qoruma söndürülmür, queue artırılmır və saxta client/IP identifikatoru əlavə olunmur. Həddən artıq trafik yenə 429 alır. Bu, replica-lar arasında paylaşılan distributed limiter deyil və hər cür Wi-Fi trafiki üçün limitsiz giriş vədi vermir.

Utilit əvvəl və sonra bütün effective Compose modelini icazəli üç sahə xaric exact müqayisə edir; shared env faylı, başqa runtime env dəyərləri, image, volume, port, MFA və digər xidmətlər saxlanmalıdır. Yalnız API eyni image ilə recreate edilir; image build/pull və DB migration yoxdur. Health və drift yoxlaması keçməzsə əvvəlki config ilə rollback edilir.

## Yoxlama və əməliyyat sərhədi

Unit sınaqları legacy pin-i, ayrı yeni pin-i, yanlış bucket/prefix/capability-ni, owner-console stdout/stderr sərhədini, image retry/pull sərhədini, private profile permissions-i və rotasiya rollback/cron qorunmasını yoxlayır. CI backup və security testlərini `discover` ilə götürür. Canlı tətbiq dəyişmədiyi üçün bu paket üçün təkrar app build-i maliyyə axınlarını sınamaq məqsədilə işə salınmır. Real bərpa, 30 nəfərlik shared-IP oxuma və 429 limit sınağının konkret nəticəsi ayrıca tarixli operator artefaktında saxlanmalıdır; unit test nəticəsi canlı tutum/bərpa sübutunun əvəzi deyil.
