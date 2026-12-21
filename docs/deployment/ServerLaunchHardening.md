# Açılışdan əvvəl server qoruması və deploy health yoxlaması

Tarix: 21 dekabr 2026. Əhatə: mövcud Hetzner dev serveri və backend deploy workflow-u. Ödəniş/kassa implementasiyası, qiymət və hesablaşma qaydaları dəyişdirilməyib.

## Canlı serverdə tətbiq edilənlər

- Aktiv platforma adminlərinin hamısında MFA qeydiyyatı yoxlanıb: 1 aktiv admin, 1 qoşulmuş, 0 qoşulmamış. Sonra yalnız API üçün `Authentication__Mfa__RequireForSuperAdmins=true` aktiv edilib. Quraşdırılmamış admin olan serverdə utilit bu dəyişikliyi rədd edir.
- API üçün Docker healthcheck əlavə edilib: 30 saniyə interval, 6 saniyə timeout, 3 cəhd, 30 saniyə başlanğıc güzəşti. Cari serverdə Docker statusu `healthy` kimi təsdiqlənib.
- API və gələcək migrator işə düşmələri üçün Linux capability-ləri çıxarılıb və `no-new-privileges` aktiv edilib. API əvvəlki qeyri-root UID 1654 ilə qalır.
- PostgreSQL, Redis və MinIO loglarına hər xidmət üzrə `10m × 3` saxlanma limiti verilib. API/frontend/Caddy üçün əvvəlki limitlər saxlanılıb.
- API, Redis, MinIO və PostgreSQL eyni mövcud image-lərlə, volume və şəbəkələri dəyişmədən ardıcıl yenidən yaradılıb. Hər addımdan sonra hazırlıq yoxlanıb.
- Dəyişiklikdən əvvəl konfiqurasiya serverdə 0700 qovluqda, 0600 fayllarla saxlanılıb. Bütün digər effective Compose ayarları müqayisə edilib; yalnız nəzərdə tutulan təhlükəsizlik sahələrinin fərqlənməsinə icazə verilib. Paylaşılan `api.env` faylı uğurlu tətbiqdə dəyişdirilməyib. SQL yazısı və migration çağırışı edilməyib.

Bu canlı runtime ayarları `/opt/ecafe/docker-compose.yml` daxilindədir. Reponun nümunə Compose faylı ilə işləyən real server konfiqurasiyasını kor-koranə əvəz etmək olmaz: cari proksi ayrıca konteynerdə və özəl Docker şəbəkəsindədir.

## Deployun sonunda yeni yoxlama

`.github/workflows/deploy-dev.yml` API başladıqdan sonra bunu çağırır:

```sh
python3 "$APP_PATH/backend/deploy/api/verify_deployment_health.py" --expected-commit "${{ github.sha }}" --timeout-seconds 120
```

Yoxlama yalnız konteynerin başlamasını kifayət saymır:

1. `ecafe-api` işləməlidir; runner-in `/app/ECafe.Release.json` markerində commit gözlənilən SHA ilə eyni olmalıdır.
2. API konteynerinin daxilindən `/health/live` və `/health/ready` cavabları `Healthy` olmalıdır. İkinci cavab cari tətbiqdə DB bağlantısını da yoxlayır.
3. Cari named Redis hesabı ilə PING uğurlu olmalıdır. Parol arqumentə və loga yazılmır; yalnız subprocess stdin-i ilə ötürülür. Mövcud comma-delimited connection formatı istifadə olunur; separator/line-break olan dəstəklənməyən credential formatı fail-closed nəticə verir.
4. Mövcud server topologiyasında MinIO-nun `http://127.0.0.1:9000/minio/health/ready` ünvanı hazır olmalıdır.
5. İctimai HTTPS sayt və hər iki API health ünvanı 200 qaytarmalıdır. Health cavabları JSON `Healthy` olmalıdır. TLS sertifikatı yoxlanır; redirect və sistem proxy-si qəbul edilmir.
6. Yoxlama boyu API konteyneri dəyişməməlidir. Köhnə, amma sağlam release yeni deploy əvəzinə uğurlu sayıla bilməz.

Public origin API-nin qorunan `HealthChecks__PublicBaseUrl`, yoxdursa `Frontend__BaseUrl` ayarından götürülür. Userinfo, path/query/fragment, düz HTTP və localhost origin qəbul edilmir. Başqa server topologiyasında sabit konteyner adları və MinIO loopback ünvanı əvvəlcədən uyğunlaşdırılmalıdır.

Retry ümumilikdə 120 saniyə ilə məhduddur, ayrıca Docker/HTTP cəhdlərinin də vaxt büdcəsi var. Uğursuz nəticə qeyri-sıfır exit kodudur; mövcud `set -e` səbəbilə GitHub deploy addımı uğursuz olur. Utilit biznes məlumatı dəyişmir və DB migration-ını avtomatik geri qaytarmır. Bu gate bütün real istifadəçi axınlarının və yük tutumunun testi deyil.

Workflow dəyişikliyi GitHub-a yayımlanıb `dev`-ə daxil ediləndən sonra avtomatik deployda işləyəcək. Lokal faylın hazırlanması GitHub workflow-unun artıq aktivləşməsi kimi təqdim edilməməlidir.

## Təkrar operator tətbiqi

```sh
python3 deploy/security/apply_launch_controls.py --expected-commit <40-simvolluq-yerləşdirilmiş-SHA>
python3 deploy/security/apply_launch_controls.py --expected-commit <40-simvolluq-yerləşdirilmiş-SHA> --apply
```

İlk çağırış plan, ikinci isə açıq tətbiqdir. Utilit yalnız mövcud `/opt/ecafe` sərhədini qəbul edir. Runtime config oxunarkən `migrate` profili də daxil edilir, amma migrator işə salınmır. Build-only API üçün cari image adı və image ID-si yoxlanır. Kənarda dəyişmiş tag, hazır olmayan admin, başqa logger növü, privileged xidmət, config drift və gözlənilməyən biznes ayarı fərqi tətbiqi dayandırır.

Uğursuzluqda fayllar bərpa olunur və toxunulmuş xidmətlərin konfiqurasiya rollback-i sınanır. Başqa operator həmin vaxt konfiqurasiyanı dəyişibsə, onun faylı kor-koranə əvəz edilmir. Rollback-in sınanması hər xidmətin mütləq bərpa edildiyi iddiası deyil; yekun health nəticəsi ayrıca təsdiqlənməlidir.

## Disk üçün birdəfəlik qulluq

Yoxlamada təxminən 40 GB diskdə 20 GB build cache və cəmi 7.2 GiB boş yer var idi. Mövcud 168 saatlıq avtomatik təmizlik həmin anda yer açmadı. Açılış hazırlığı çərçivəsində açıq operator əməliyyatı ilə yalnız son 24 saatda istifadə edilməyən build cache təmizləndi; 8 GB cache ehtiyatı saxlanıldı. Boş yer təxminən 11.8 GiB oldu. Konteyner/image/volume inventarı dəyişmədi, backup başlamadı və bu utilit mesaj göndərmədi.

```sh
python3 deploy/security/cleanup_launch_cache.py --expected-commit <40-simvolluq-yerləşdirilmiş-SHA>
python3 deploy/security/cleanup_launch_cache.py --expected-commit <40-simvolluq-yerləşdirilmiş-SHA> --apply
```

Bu utilit lokal Docker və default builder yoxlamasını, backup/disk kilidlərini, inventory müqayisəsini və əvvəl/sonra health yoxlamasını istifadə edir. `--all`, image/container/volume/system prune əməliyyatları yoxdur. 24 saatlıq selector yalnız bu açıq birdəfəlik əməliyyata aiddir; avtomatik 168 saatlıq siyasət dəyişdirilməyib. Cache silinməsi növbəti build-i ləngidə bilər; işləyən tətbiq məlumatı silinmir. [Docker prune selector və reserve qaydaları](https://docs.docker.com/reference/cli/docker/buildx/prune/).

## Yoxlanıb düzgün olanlar

- API və Redis host portu yayımlamır; PostgreSQL və MinIO yalnız localhost-da, ictimai trafik isə Caddy 80/443 portlarındadır.
- Redis default hesabı bağlıdır, anonim PING rədd edilir. API cache/realtime hesabları ayrıdır; geniş admin hesabı API-də istifadə olunmur. ACL read-only mount-dur.
- API production rejimindədir, cari HTTPS origin icazəlidir, Data Protection açarları ayrıca qorunan volume-da saxlanılır. Köhnə config nüsxələri 0600, Redis credential qovluğu 0700-dür.
- Backup job-u cron-da var; son gündəlik upload və xarici heartbeat qəbul olunub. SMTP TLS/auth yoxlaması uğurludur. Əvvəlki `delivery_failed` tarixi hadisə kimi saxlanılıb, saxta uğurla əvəz edilməyib.
- Alert relay readiness 200-dür; aggregate qeydlərdə pending/dead mesaj yoxdur. Test adı ilə yeni e-poçt/Telegram mesajı göndərilməyib.

## Qalan sərhədlər

- Deploy hesabı host səviyyəli `sshd -T` və `ufw status` oxumaq üçün root/sudo icazəsinə malik deyil. Docker xidmət portları yoxlanıb, amma bütöv host/provider firewall və effective SSH siyasətinin administrator yoxlaması qalıb. Əlavə səlahiyyət əldə etmək üçün Docker vasitəsilə host sərhədi keçilməyib.
- Gündəlik upload/heartbeat arxivin tam bərpasını sübut etmir. Son gündəlik qeyddə readback/restore təsdiqi yoxdur. Yeni təcrid olunmuş bərpa üçün qorunan lokal recovery açarı və konkret backup seçimi tələb olunur; şəxsi decryption açarı serverə köçürülməyib.
- Real istifadəçi ilə bütün browser/rol axınları və açılış yükü bu əməliyyatda sınaqdan keçirilməyib. Proseslər üçün yeni sərt RAM/CPU limitləri ölçüsüz tətbiq edilməyib. Mövcud resurs snapshot-u load-capacity zəmanəti deyil.
