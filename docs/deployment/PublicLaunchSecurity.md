# Public açılış: təhlükəsizlik düzəlişləri və serverdə qalan addımlar

Tarix: 20 dekabr 2026. Bu paket ödəniş və kassa implementasiyalarını dəyişmir.

## Kodda nə dəyişdi?

1. **Web girişinə başqa saytdan müdaxiləyə qarşı əlavə qoruma.** `AuthController` üçün `BrowserAuthOriginFilter` giriş, qeydiyyat, refresh, logout və digər dəyişdirici web auth sorğularında mənbəni yoxlayır. `Origin` varsa onun tək və etibarlı olması tələb edilir. Yoxdursa `Referer`-in origin-i yoxlanır. Hər ikisi yoxdursa və ya `Origin: null` gəlirsə, sorğu 403 ilə rədd edilir. Rədd qərarı model binding, auth handler və kuki dəyişməsindən əvvəldir. CORS bu yoxlamanın əvəzi sayılmır.
2. **Ümumi restoran/menyu fayllarında cari aidiyyət.** Authenticated fayl girişində restoran hüququ köhnə JWT claim-indən deyil, mövcud `IUserRestaurantAccessCache` müqaviləsi vasitəsilə cari DB-dən yoxlanır. Aidiyyət ləğv edilibsə, DB yoxlaması alınmırsa və ya servis yoxdursa, fayl verilmir. Sinxron giriş üsulu həmin restoran/menyu yoxlamasını ötürə bilmir. Müvəqqəti upload sahiblik üstünlüyü saxlanılıb; müqavilə və kampaniya icazə siyasətləri saxlanılıb. İctimai şəkil endpoint-i ayrıca əvvəlki public fayl siyasətini saxlayır: artıq ictimai olan şəkil şəxsi sənəd kimi təqdim edilmir.
3. **Production Compose nümunəsində daxili API portu.** API-nin host portu standartda `127.0.0.1:8080` ünvanına bağlanır. Bu şablon dəyişikliyidir; hazırda işləyən server və başqa deployment üsulları avtomatik dəyişmir.

Bu paket öz-özünə heç bir adminin MFA ayarını aktivləşdirmir, firewall dəyişmir, CI-ni GitHub-da işə salmır və deploy etmir. DB schema dəyişikliyi və migration yoxdur. Köhnə web/native token formatları saxlanılır.

## Serverdə əvvəlcədən hazırlanmalı ayarlar

### 1. Etibarlı sayt ünvanları

API-nin qorunan runtime ayarlarında real HTTPS domenləri dəqiq göstərilməlidir. Aşağıdakılar yalnız nümunədir:

```text
Cors__AllowedOrigins__0=https://ecafe.example
Cors__AllowedOrigins__1=https://admin.ecafe.example
Frontend__BaseUrl=https://ecafe.example
```

Filter etibarlı mənbələri `Cors:AllowedOrigins` və `Frontend:BaseUrl` dəyərlərindən götürür. Production və digər qeyri-local mühitlərdə yalnız HTTPS qəbul edilir; HTTP origin yalnız Development/Local üçün mümkündür. Wildcard, `null`, username/password daxil edilmiş URL, origin yerinə path/query/fragment və domenə oxşayan saxta sonluqlar qəbul edilmir. Port da origin-in bir hissəsidir. `Host` və `X-Forwarded-Host` bu icazəni yaratmır.

`Frontend:BaseUrl` filter üçün mənbə ola bilər, amma CORS siyasətini avtomatik genişləndirmir. Ayrı frontend domenindən credential sorğuları üçün həmin domen `Cors:AllowedOrigins`-də də olmalıdır. Proxy `Origin`/`Referer`-i əsassız silməməlidir. Brauzerin normal POST sorğularında göndərdiyi `Origin` əlavə frontend dəyişikliyi tələb etmir. Privacy aləti hər iki mənbə başlığını silərsə, web auth sorğusu təhlükəsiz şəkildə rədd edilir.

Postman/server script-i web auth endpoint-ini istifadə edirsə, artıq mənbə başlığı verməlidir. Native `/api/v1/mobile/auth/*` endpoint-ləri bu filterə daxil deyil: əvvəlki HTTPS və body-token müqaviləsi qalır, brauzer kukisinə etibar etmir. Development Swagger-dən web giriş test ediləcəksə, onun dəqiq origin-i local etibarlı siyahıda göstərilməlidir.

### 2. Platforma adminləri üçün məcburi MFA

Mexanizm əvvəldən var. Əvvəl hər platforma admini Authenticator qoşmalı, bir giriş və birdəfəlik bərpa kodu yoxlanmalı, qalan bərpa kodları qorunan yerdə saxlanmalıdır. Sonra operator API runtime ayarında bunu aktivləşdirir:

```text
Authentication__Mfa__RequireForSuperAdmins=true
```

Hazırlıq bitmədən bu ayarı açmaq qoşulmamış adminlərin girişini bağlaya bilər. Məcburi rejimdə MFA-sız köhnə admin sessiyası ilə biznes API və SignalR girişinin rədd edilməsi də yoxlanmalıdır. Artıq MFA qoşmuş hesab üçün ikinci faktor tələbi bu ayar false olsa belə qalır. Hazırkı əhatə platforma adminidir; sahibkar/menecer MFA-sı bu paketə daxil deyil. Ətraflı ardıcıllıq: [AdminMfa.md](AdminMfa.md).

### 3. HTTPS və özəl xidmətlər

İstifadəçi internetdən HTTPS reverse proxy-yə gəlməlidir. PostgreSQL, Redis və MinIO idarəetmə portları açıq internetə verilməməlidir. API-nin daxili portuna birbaşa internet yolu olmamalıdır. Production mühiti, Secure kuki, icazəli CORS, etibarlı proksi IP-ləri və təhlükəsizlik başlıqları yerləşdirilmiş versiyada təsdiqlənməlidir.

Compose nümunəsinin yeni default-u host üzərindəki reverse proxy-yə uyğundur. Proxy başqa konteynerdədirsə, konteynerin `127.0.0.1` ünvanı host deyil: API və proxy üçün özəl Docker şəbəkəsi istifadə olunmalı və host portuna çıxmaq məcburiyyəti aradan qaldırılmalıdır. Şəbəkə modeli təsdiqlənmədən bu dəyişikliyi işləyən topologiyaya tətbiq etməyin.

`ECAFE_API_BIND_ADDRESS` yalnız zəruri özəl host interfeysi üçün operator tərəfindən dəyişdirilə bilər. Bu dəyişən Compose interpolation mühitinə və ya Compose `.env` faylına aiddir; təkcə API `env_file`-na əlavə etmək port binding-ini dəyişmir. `0.0.0.0` seçmək qorunan default-u genişləndirir; internetə birbaşa çıxışı bağlamaq məsuliyyəti firewall/proxy qaydaları ilə ayrıca həll edilməlidir.

### 4. Açılışdan əvvəl son yoxlamalar

- Dəqiq image/commit versiyası və uyğun frontend yerləşdirilsin. Başqa branch-də yeni modul əlavə edilibsə, onun icazə sərhədləri ayrıca yoxlanılsın.
- Düzgün domenlə giriş, səhifəni yeniləmək və çıxış işləsin. Etibarsız və mənbəsiz web auth sorğusu handlerə çatmadan 403 alsın.
- Ayrı test restoranlarında rollar, məxfi sənəd/hesabat ixracı, əməkdaşın deaktiv edilməsi və yalnız bir restoran təyinatının ləğvi yoxlanılsın. Əvvəl ictimai edilmiş menyu şəkillərinin public qalması məxfi sənəd sızıntısı ilə qarışdırılmasın.
- Admin məcburi MFA və bir cihazın ləğvi yoxlanılsın. Test/ortaq admin hesabları real istifadədən çıxarılsın.
- Son commit üçün CI və NuGet audit nəticəsi uğurlu olsun; vacib buraxılmış testlər izah edilsin. Çox instansiyada sorğu limitlərinin hələ proses daxilində olduğunu nəzərə alın.
- Son serverdənkənar backup, tələb olunan DB/faylların bərpası, əvvəlki image-ə qayıtma və məsul şəxsə xəta xəbərdarlığının çatması təsdiqlənsin. `health/ready` yalnız DB bağlantısını yoxlayır; Redis, bildiriş, bərpa və bütün biznes axınının sağlamlığına zəmanət deyil.
- Gözlənilən açılış trafiki ilə resurs və gecikmə ölçülsün. Bu paket load-capacity və DDoS dayanıqlığı ölçümü deyil.

## Mənbələr və yoxlama sərhədi

Əsas implementasiyalar: `src/ECafe.Api/Security/BrowserAuthOriginFilter.cs`, `src/ECafe.Api/Controllers/AuthController.cs`, `src/ECafe.Application/Services/File/Concrete/FileAccessPolicy.cs`, `deploy/api/docker-compose.production.yml`.

Əlavə regresiya: `BrowserAuthOriginTests`, `FileLiveMembershipTests`. Mövcud `MobileAuthHttpTests` daxilində yalnız web sorğularına brauzerin göndərdiyi Origin əlavə olunub; native sorğuları əvvəlki kimi mənbə başlığı olmadan işləyir. Digər rol, fayl, MFA və sessiya testləri də yoxlama paketinə daxildir. Dəqiq icra nəticələri və artefakt yolları yekun dəyişiklik hesabatında qeyd edilir.

Yanaşma üçün [OWASP CSRF Prevention](https://cheatsheetseries.owasp.org/cheatsheets/Cross-Site_Request_Forgery_Prevention_Cheat_Sheet.html) və [OWASP Authorization](https://cheatsheetseries.owasp.org/cheatsheets/Authorization_Cheat_Sheet.html) nəzərə alınıb. Standarta uyğunluq sertifikatı və ya bütün sayt üzrə zəifliksiz olma iddiası verilmir.
