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

- `MfaManager`: giriş, aktivləşdirmə və telefon dəyişmə axını, istifadəçi kilidi,
  transaction, uğursuz cəhdlərin saxlanması və commit-dən sonra sessiya keşinin ləğvi.
- `MfaSessionGuard`: cari principal, DB rolu, sessiya versiyası, aktiv cihaz və recovery icazəsi yoxlamaları.
  Yalnız oxuyur; açar dəyişmir, yazı saxlamır, transaction və commit idarə etmir. Scoped interfeyslə istifadə olunur.
- `MfaPendingSetupPolicy`: gözləyən QR-ın məqsədi, cihazı, sessiya versiyası, müddəti və 5 cəhd limiti.
  Domain qatında saf qaydadır: bazaya və HTTP-yə çıxmır, verilən obyekti dəyişmir.
- `MfaCredentialService`: quraşdırma açarının şifrələnməsi, TOTP yoxlaması, işlənmiş vaxt addımı,
  bərpa kodlarının hash siyahısı və birdəfəlik istifadəsi. Bazaya yazmır və commit etmir.
- `MfaSecurityNotifier`: sirrsiz audit və istifadəçinin dilində e-poçt outbox qeydləri.
  Transaction açmır, `SaveChanges` və commit çağırmır, sessiyanı bağlamır.
- `MfaSecrets`: təsadüfi açar/kod yaradılması, standart OTP.NET yoxlaması və sabit müddətli hash müqayisəsi.

Kod bölgüsü API cavablarını, MFA müddətlərini, kod formatını, Data Protection purpose dəyərini
və rollback qaydalarını dəyişmir. Refaktor üçün əlavə DB migration tələb olunmur.

### Refaktorda ACID Sərhədi

- **Atomicity:** yeni faktor, recovery kitabı, istifadə edilmiş icazə, sessiya versiyası, ləğv edilmiş
  sessiyalar, audit və məktub outbox-u birlikdə commit edilir. Hər hansı yazı uğursuz olsa hamısı rollback edilir.
- **Consistency:** cari admin/aktiv sessiya, düzgün yeni telefon kodu, ilkin expiry və cəhd limiti
  yoxlanmadan dəyişiklik tamamlanmır. Enrollment və replacement bir-birinin təsdiqini qəbul etmir.
- **Isolation:** istifadəçinin PostgreSQL kilidi transaction daxilində alınır; paralel sorğular eyni
  recovery icazəsini iki dəfə işlədə bilmir. Refaktor bu kilidi və onun çağırılma sırasını dəyişmir.
- **Durability:** uğurlu nəticə PostgreSQL commit-dən sonra qaytarılır; sessiya keşi və açıq bağlantılar
  yalnız bundan sonra ləğv edilir. Commit olunmuş vəziyyət yeni DB bağlantısından da oxunur.

Səhv parol və kod cəhdlərinin saxlanması məqsədli istisna deyil, ayrıca uğurlu təhlükəsizlik yazısıdır:
sayğac və lockout saxlanır, amma MFA açarı dəyişdirilmir. Buna görə əsas axında transaction sərhədləri
görünən qalıb; köməkçi xidmətlərə gizli transaction və commit əlavə edilməyib.

Qeydiyyat və telefon dəyişməsi eyni `ActivatePendingCredentialAsync` yoxlamasından istifadə edir.
Material xidmətdə `TryConfirmEnrollment` adı hər iki axına uyğun `TryActivatePendingSecret`,
`ResumeEnrollment` isə `ResumePendingSetup` olaraq dəqiqləşdirilib. Bunlar daxili xidmət adlarıdır;
HTTP endpoint-ləri, payload-lar və frontend davranışı dəyişmir.

## API Müqaviləsi

- `POST /api/v1/user/login`: adi girişdə əvvəlki `{accessToken}` və HttpOnly refresh cookie qalır.
- MFA tələb ediləndə login cavabı `{mfaRequired:true,challengeToken,expiresAt}` olur; cookie yazılmır.
- `POST /api/v1/user/mfa/verify`: `{challengeToken,code}`. Uğurda normal web giriş cavabı və cookie.
- `GET /api/v1/user/mfa/status`: `{enabled,required,recoveryCodesRemaining}`. Yalnız admin.
  Yeni versiyada `canReplaceAuthenticator` və `recoveryAuthorizationExpiresAt` də qaytarılır;
  köhnə cavabda bu sahələr yoxdursa frontend dəyişmə icazəsini aktiv saymır.
- `POST /api/v1/user/mfa/enrollment`: `{currentPassword}` -> `{sharedKey,authenticatorUri,expiresAt}`.
- `POST /api/v1/user/mfa/enrollment/confirm`: `{code}` -> `{recoveryCodes:[...]}`. Bütün köhnə sessiyalar bağlanır.
- `POST /api/v1/user/mfa/recovery-codes`: `{currentPassword,code}` -> yeni bərpa kodları.
  Burada yalnız yeni TOTP kodu qəbul edilir; köhnə bərpa kodları ləğv olunur və bütün sessiyalar bağlanır.
- `POST /api/v1/user/mfa/replacement`: `{currentPassword}` -> `{sharedKey,authenticatorUri,expiresAt}`.
- `POST /api/v1/user/mfa/replacement/confirm`: `{code}` -> `{recoveryCodes:[...]}`.

## Telefon İtirildikdə

1. Admin parolu və əvvəldən saxladığı birdəfəlik recovery kodu ilə daxil olur.
2. Yalnız həmin giriş həmin cihaz sessiyasında 5 dəqiqəlik server icazəsi yaradır.
   Adi TOTP ilə giriş, açıq sessiya, parolu bilmək və frontend claim-i bu icazəni vermir.
3. Profilin təhlükəsizlik bölməsində Authenticator-u dəyişmək əməliyyatını seçib cari parolu yenidən təsdiqləyir.
4. Yeni QR kodunu yeni telefonda skan edib oradakı 6 rəqəmli kodu yazır.
   Bu təsdiqə qədər köhnə telefonun açarı və qalan recovery kodları işləməyə davam edir.
5. Təsdiq uğurlu olanda köhnə açar və köhnə recovery kodları birlikdə ləğv edilir,
   10 yeni recovery kodu bir dəfə göstərilir və bütün köhnə tab/cihaz sessiyaları bağlanır.
   Yeni kodları qorunan yerdə saxladıqdan sonra yeni telefondakı növbəti TOTP ilə yenidən daxil olur.

İcazə ilk recovery girişindən 5 dəqiqə sonra bitir. Refresh, QR ekranına yenidən daxil olmaq və parolu
yenidən yazmaq müddəti uzatmır. Eyni cihaz həmin müddətdə eyni QR-ı davam etdirə bilər; yanlış yeni
telefon kodlarının sayı sıfırlanmır. Sonuncu recovery kodu ilə daxil olunduqda da ikinci recovery kodu tələb
olunmur. Müddət bitərsə yeni istifadə olunmamış recovery kodu ilə yenidən giriş lazımdır.

Telefon da, bütün recovery kodları da itibsə, bu axın parolla MFA-nı keçməyə imkan vermir.
Operator üçün şəxsiyyət yoxlamalı ayrıca bərpa proseduru bu dəyişiklikdə əlavə edilmir.

Təsdiq uğurlu olub cavab şəbəkə xətasına görə itməsinə baxmayaraq, yeni telefonda skan edilmiş
Authenticator işləyir. Onun növbəti kodu ilə daxil olub cari parol və yeni TOTP ilə recovery kodlarını
yenidən yaratmaq olar. Dəyişmə sorğusunu avtomatik təkrar göndərmək və köhnə faktoru geri açmaq olmaz.

### Server Qorumaları

- İcazə serverdə refresh-token ailəsinə bağlıdır; JWT və client body-si onun mənbəyi deyil.
- Hər dəyişiklik cari DB hesabını, rolunu, sessiyanı və sessiya versiyasını user kilidi altında yenidən yoxlayır.
- Yeni açar Data Protection ilə yalnız gözləyən vəziyyətdə şifrəli saxlanır; köhnə aktiv açar yerində qalır.
- Başqa cihaz mövcud, müddəti bitməmiş gözləyən QR-ı dəyişə və təsdiqləyə bilmir.
- 5 yanlış kod cəhdindən sonra gözləyən təsdiq bağlanır. Adi login bu ayrıca sayğacı sıfırlamır.
  Mövcud hesab lockout-u, admin icazəsi, JSON/ölçü limitləri, HTTP rate limit və `no-store` saxlanılır.
- Yeni faktorun aktivləşməsi, icazənin istifadəsi, recovery kitabının yenilənməsi, sessiyaların ləğvi,
  `MfaAuthenticatorReplaced` auditi və təhlükəsizlik məktubu eyni transaction-da tamamlanır.
  DB/outbox xətasında dəyişikliklər rollback edilir; sessiya keşi və SignalR yalnız commit-dən sonra ləğv olunur.
- Yeni `MfaRecoveryAuthorizationInvalid` mövcud biznes xəta formatında `409` qaytarır;
  ləğv edilmiş/köhnəlmiş sessiya yenə `SessionInvalid` (`401`) alır.
- `20261203132738_MfaAuthenticatorRecovery` migration-u iki nullable icazə tarixi və gözləyən
  təsdiqin məqsəd/sayğac sahələrini əlavə edir. Köhnə sessiyalara avtomatik bərpa icazəsi verilmir.
  Mövcud gözləyən aktivləşdirmələrin cəhd sayı migration zamanı qorunur.

### Telefon Dəyişmə Testləri

1. Adi TOTP girişi ilə yeni telefon qoşmaq olmaz; recovery girişi ilə əməliyyat görünür.
2. Səhv cari parol yeni QR yaratmır. Yeni telefon kodu təsdiqlənmədən köhnə faktor dəyişmir.
3. QR ekranını eyni cihazda yenidən açmaq eyni açarı və ilk bitmə tarixini qaytarır.
4. Başqa sessiya, vaxtı bitmiş icazə, deaktiv hesab və köhnə sessiya versiyası təsdiq vermir.
5. Beş səhv yeni telefon kodundan sonra QR-ı yenidən açmaq və adi giriş limiti sıfırlamır.
6. Uğurda yeni 10 kod saxlanır, köhnə açar və istifadə olunmamış köhnə recovery kodu qəbul edilmir.
7. Digər tab/cihaz çıxır; cavabdan əvvəl gələn sessiya ləğvi yeni recovery kodlarının ekranını silmir.
8. İki paralel təsdiqdən yalnız biri dəyişiklik edir; DB/outbox sınaq xətası bütöv rollback edir.
9. Adi müştərinin login/refresh/logout və biznes axınları dəyişmir.

Bu sınaqlar yalnız sintetik lokal hesablarda aparılır. QR, parol və recovery kodlarını ekran görüntüsünə,
çata və repoya daxil etməyin. Canlıya migration və uyğun frontend ayrıca deploy edilməlidir.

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

### Recovery ilə Telefon Dəyişməsindən Sonra

3 dekabr 2026: tam backend dəstində 2077 test keçdi, 0 uğursuz, ayrıca mühit tələb edən 180 sınaq buraxıldı.
Əlavə olaraq yalnız loopback-də yeni PostgreSQL 15 konteynerində 114 real DB regressiya testi keçdi.
Login/refresh/logout, SignalR, profil/restoran sərhədləri, e-poçt, ödəniş və rollback qorumaları yoxlandı.
Son dəqiqləşdirmədən sonra 65 MFA unit/müqavilə testi və 14 real PostgreSQL sınağı, cəmi 79 test yenidən keçdi.
Real transactional outbox artıq yazını saxladıqdan sonra baş verən xəta da tam rollback edildi.
Yalnız bu işin yaratdığı test konteyneri və anonim volume-u təmizləndi.
Bu nəticələr canlı mühitdə test aparıldığı demək deyil; canlı baza, açarlar və həqiqi admin hesabları istifadə edilmədi.

### Clean Code və Sessiya Policy Refaktorundan Sonra

3 dekabr 2026: Release build və tam backend dəsti keçdi: 2099 uğurlu, 0 uğursuz, ayrıca mühit tələb edən 180 sınaq buraxıldı.
MFA üzrə 87 unit/müqavilə testi və ayrıca lokal PostgreSQL 15-də 14 real DB testi keçdi.
Yeni 22 sınaq saf policy-nin yan təsirsizliyini, məqsəd/expiry/cihaz/versiya/cəhd sərhədlərini,
etibarsız principal-ın `SessionInvalid` cavabını və scoped DI qeydiyyatını yoxlayır.
DB sınaqları paralel təsdiqi, resume, refresh, birdəfəlik icazəni və artıq saxlanmış outbox yazısından sonra bütöv rollback-i təsdiqlədi.

Refaktor HTTP endpoint, DTO, token rotasiyası, şifrələmə purpose-u və mövcud migration fayllarını dəyişmədi.
Əvvəlki MFA bərpa işi qorundu; yalnız bu işin test konteyneri və onun anonim volume-u təmizləndi.
Frontendə və canlı sistemə toxunulmadı; commit və push edilmədi.
