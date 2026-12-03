# Admin MFA

## Nə dəyişir?

Platforma admininin (rol 1) parolunu bilmək artıq onun MFA ilə qorunan hesabına giriş üçün kifayət etmir.
Parol düzgün olduqda server yalnız 5 dəqiqəlik təsdiq sorğusu verir. Bu hələ sessiya deyil:
JWT, refresh token və yeni cookie verilmir, SignalR açılmır. Authenticator kodu və ya birdəfəlik
bərpa kodu yoxlanandan sonra normal cihaz sessiyası yaranır.

Adi müştərilər, sahibkarlar, menecerlər, ofisiantlar və mətbəx istifadəçilərinin giriş qaydası dəyişmir.
Bu mərhələdə MFA yalnız platforma adminləri üçündür.

## Canlıya Təhlükəsiz Keçid

Bu sənəd öz-özünə heç bir canlı ayarı dəyişmir. Commit, push və deploy ayrıca təsdiq tələb edir.

1. Backend migration və uyğun frontend birlikdə deploy edilməlidir.
2. `Authentication:Mfa:RequireForSuperAdmins` ilkin qoşulma üçün `false` qalır. Bu mərhələ
   bütün adminlər üçün riskin bağlandığı demək deyil: hələ qoşulmamış admin parolla daxil ola bilər.
   MFA-nı artıq qoşmuş admin isə bu ayar `false` olsa belə həmişə ikinci kod verməlidir.
3. Hər admin öz hesabında profilin təhlükəsizlik bölməsini açır və cari parolunu təsdiqləyir.
4. QR kodu telefonundakı TOTP Authenticator tətbiqində skan edir və yeni 6 rəqəmli kodla təsdiqləyir.
   QR yalnız brauzerdə hazırlanır, xarici QR saytına göndərilmir. Quraşdırma açarı 10 dəqiqə etibarlıdır.
5. Verilən 10 bərpa kodunu şifrəli parol menecerində və ya ayrıca qorunan offline yerdə saxlayır.
   Açarı, QR-ı və kodları çata, loga, açıq TXT faylına və ya repoya qoymaq olmaz.
6. Aktivləşdirmə bütün əvvəlki cihaz sessiyalarını bağlayır. Yeni kodla yenidən giriş və bir bərpa kodu ilə
   giriş yoxlanır. İstifadə edilən bərpa kodu ikinci dəfə işləməməlidir.
   Aktivləşdirmədə işlədilmiş 6 rəqəmli kodu təkrar yazmayın; tətbiqdə növbəti 30 saniyəlik kodun yaranmasını gözləyin.
7. Bütün platforma adminlərinin hazırlığı təsdiqləndikdən sonra operator serverin qorunan runtime
   konfiqurasiyasında `Authentication__Mfa__RequireForSuperAdmins=true` təyin edib API-ni yenidən deploy edir.
8. Artıq qoşulmamış admin yeni girişdə `MfaEnrollmentRequired` alır; parol-only refresh, biznes API və
   SignalR da MFA təsdiqi olmayan köhnə admin sessiyasını qəbul etmir. Adi müştəri təsirlənmir.

Məcburi rejimi bütün adminlər qoşulmadan açmaq onları sistemdən kənarda qoya bilər. Belə halda
operator ilkin qoşulma mərhələsini yalnız nəzarətli qısa vaxt üçün bərpa etməlidir. Bu ayarın söndürülməsi
artıq MFA aktiv hesabın ikinci kod tələbini söndürmür. Açıq, parolla MFA-söndürmə endpoint-i yoxdur.

## Kodun Məsuliyyətləri

- `MfaManager`: giriş və aktivləşdirmə axını, cari admin/sessiya yoxlamaları, istifadəçi kilidi,
  transaction, uğursuz cəhdlərin saxlanması və commit-dən sonra sessiya keşinin ləğvi.
- `MfaCredentialService`: quraşdırma açarının şifrələnməsi, TOTP yoxlaması, işlənmiş vaxt addımı,
  bərpa kodlarının hash siyahısı və birdəfəlik istifadəsi. Bazaya yazmır və commit etmir.
- `MfaSecurityNotifier`: sirrsiz audit və istifadəçinin dilində e-poçt outbox qeydləri.
  Transaction açmır, `SaveChanges` və commit çağırmır, sessiyanı bağlamır.
- `MfaSecrets`: təsadüfi açar/kod yaradılması, standart OTP.NET yoxlaması və sabit müddətli hash müqayisəsi.

Kod bölgüsü API cavablarını, MFA müddətlərini, kod formatını, Data Protection purpose dəyərini
və rollback qaydalarını dəyişmir. Refaktor üçün əlavə DB migration tələb olunmur.

## API Müqaviləsi

- `POST /api/v1/user/login`: adi girişdə əvvəlki `{accessToken}` və HttpOnly refresh cookie qalır.
- MFA tələb ediləndə login cavabı `{mfaRequired:true,challengeToken,expiresAt}` olur; cookie yazılmır.
- `POST /api/v1/user/mfa/verify`: `{challengeToken,code}`. Uğurda normal web giriş cavabı və cookie.
- `GET /api/v1/user/mfa/status`: `{enabled,required,recoveryCodesRemaining}`. Yalnız admin.
- `POST /api/v1/user/mfa/enrollment`: `{currentPassword}` -> `{sharedKey,authenticatorUri,expiresAt}`.
- `POST /api/v1/user/mfa/enrollment/confirm`: `{code}` -> `{recoveryCodes:[...]}`. Bütün köhnə sessiyalar bağlanır.
- `POST /api/v1/user/mfa/recovery-codes`: `{currentPassword,code}` -> yeni bərpa kodları.
  Burada yalnız yeni TOTP kodu qəbul edilir; köhnə bərpa kodları ləğv olunur və bütün sessiyalar bağlanır.

Native/mobile login də eyni backend MFA yoxlamasından keçir, yəni alternativ parol-only giriş yoxdur.
Native admin client ikinci mərhələni dəstəkləməyənədək admin MFA girişi uyğun web interfeysindən edilməlidir.
Adi müştərinin native login/refresh/logout müqaviləsi dəyişmir.

## Qorumalar

- Challenge təsadüfi 256-bit dəyərdir; bazada yalnız hash saxlanır, URL-də daşınmır.
- Challenge bir dəfə istifadə olunur, cari istifadəçi sessiya versiyasına bağlıdır. Parol/email dəyişikliyi,
  logout-all və hesab deaktivliyi köhnə təsdiqin işləməsinə imkan vermir.
- 5 yanlış MFA cəhdindən sonra challenge bağlanır. Mövcud hesab lockout-u və HTTP giriş limiti də saxlanır.
  Yeni challenge yaratmaq mövcud uğursuz giriş sayğacını sıfırlamır.
- TOTP 30 saniyəlikdir; saat fərqi üçün yalnız bir əvvəlki və bir sonrakı addım qəbul edilir.
  Uğurlu addım bazada qeyd olunur, eyni kod hətta ayrı challenge-də təkrar işləməz.
- 10 bərpa kodunun hər biri 128-bit təsadüfidir. Bazada yalnız SHA-256 hash-ləri saxlanır.
- User kilidi bütün kod istifadəsini, challenge istehlakını və sessiya yaranmasını eyni PostgreSQL
  transaction-da ardıcıllaşdırır. Yarımçıq əməliyyatda həm sessiya, həm kod istifadəsi geri alınır.
- Refresh rotasiyası həmin cihazın MFA təsdiqini saxlayır. Müştərinin göndərdiyi `mfaVerified` dəyərinə etibar edilmir.
- MFA sirri ASP.NET Core Data Protection ilə şifrələnir. Bazanın nüsxəsi təkbaşına bu sirri açmır.
- Data Protection key ring davamlı volume-da qalmalıdır; bütün API nüsxələri eyni qorunan key ring-i paylaşmalıdır.
  Mövcud backup artıq `data-protection-keys.tar` faylını şifrəli arxivə daxil edir. Bərpada baza ilə həmin açarlar
  da bərpa olunmalıdır; yeni təsadüfi açar yaratmaq köhnə MFA sirlərini aça bilməz.
- Aktivləşdirmə və bərpa kodlarının yenilənməsi sirrsiz auditə, təhlükəsizlik məktubu isə transactional outbox-a yazılır.
- Sentry/loglara request body, OTP, recovery kodu, challenge və quraşdırma açarı göndərilmir. TLS tələb olunur.

TOTP real vaxt phishing hücumuna tam davamlı deyil. Bu, oğurlanmış parol riskini azaldır;
gələcəkdə passkey/WebAuthn ayrıca daha güclü mərhələ ola bilər.

## Test Siyahısı

1. Adi müştəri web/native login, refresh, logout, rezervasiya və sifariş axınını əvvəlki kimi tamamlayır.
2. Admin yanlış parolla QR, challenge və ya sessiya ala bilmir.
3. MFA aktiv admin düzgün parolla yalnız challenge alır; yeni cookie/sessiya hələ yoxdur.
4. Düzgün TOTP-dən sonra giriş və real vaxt bildirişi işləyir. Yanlış/vaxtı bitmiş kod giriş vermir.
5. Eyni TOTP, challenge və bərpa kodu ikinci dəfə qəbul edilmir.
6. Eyni challenge iki paralel sorğuda təsdiqlənəndə yalnız bir sessiya yaranır.
7. Baza yazısında sınaq xətası kodu istehlak etmədən rollback edir; düzgün təkrar cəhd işləyir.
8. Aktivləşdirmə zamanı outbox yazısı uğursuz olsa nə MFA yarımçıq aktiv olur, nə sessiyalar yarımçıq bağlanır.
9. QR başqa cihaz sessiyasından, köhnə sessiya versiyası ilə və 10 dəqiqədən sonra təsdiqlənə bilmir.
10. MFA aktivləşəndə bütün əvvəlki tab/cihazlar çıxır. Bərpa kodları yalnız bir dəfə göstərilir.
11. Məcburi rejimdə MFA-sız admin refresh/API/SignalR işlətmir; müştəri hələ əvvəlki kimi işləyir.
12. Redis dayanması MFA kodu istehlakını yaddaş fallback-inə keçirmir; əsas qərar PostgreSQL-də qalır.

Avtomatik sınaqlar sintetik məlumat və loopback-də ayrıca test bazaları istifadə edir. Canlı bazaya migration
və ya test tətbiq etməyin. `AdminMfaTests` in-memory müqavilələri, `AdminMfaPostgresTests.cs` isə real transaction,
paralellik və rollback sınaqlarını saxlayır; PostgreSQL sınaqları mövcud `ECAFE_STOCK_TEST_CONNECTION`
mühit dəyişəninin təhlükəsiz lokal test cluster-ə bağlanmasını tələb edir.

## Hazırlıq Yoxlaması: 3 Dekabr 2026

- Release build: xəta və xəbərdarlıq yoxdur.
- Tam backend dəsti: 2041 keçdi, 0 uğursuz, ayrıca mühit tələb edən 174 sınaq buraxıldı.
- PostgreSQL 17-də MFA ilə birlikdə login/refresh/logout/SignalR regressiyaları: 136 keçdi, buraxılan yoxdur.
- PostgreSQL 15-də son MFA dəsti: 31 unit/müqavilə və 7 real DB sınağı, cəmi 38 keçdi.
  Buraya son əlavə olunan web/native parol mərhələsinin cookie/token verməməsi yoxlamaları da daxildir.
- Yeni OTP asılılığı daxil olmaqla NuGet təhlükəsizlik auditi keçdi.
- Test konteynerləri yalnız loopback-də ayrıca boş bazalardan istifadə etdi; canlıya heç nə tətbiq edilmədi.

Bu nəticələr deploy və həqiqi admin hesabında Authenticator qoşulmasının yerinə keçmir. Məcburi rejimin
aktivləşdirilməsi yuxarıdakı mərhələli keçidə uyğun ayrıca tamamlanmalıdır.

### Refaktordan Sonra

3 dekabr 2026 yoxlaması: tam backend dəstində 2055 test keçdi, 174 ayrıca inteqrasiya testi buraxıldı.
MFA və çıxarılmış xidmətlər üçün 43 test, ayrıca lokal PostgreSQL 15-də 7 paralellik/rollback/schema sınağı keçdi.
Şifrələmə purpose dəyəri, kodların birdəfəlik istifadəsi, əvvəlki API cavabları və commit sərhədləri saxlanıldı.
Frontendə və canlı sistemə dəyişiklik edilmədi. Test konteyneri və onun anonim volume-u təmizləndi.
