# #160: Bağlanmış satışın uçot düzəlişi

Yanlış və ya təkrar satış düzəlişi ilkin satışa əlavə edilən ayrıca audit
qeydidir. Sifariş, ilkin ödəniş, refund, stok və əvvəlki dövrün satış/faiz
yekunu dəyişmir. Müştəriyə faktiki pul qaytarılması bu əməliyyat deyil.

## Səlahiyyət və yazı

Mövcud Manager + ManagePayments, canlı cihaz sessiyası və həmin restoranın
aktiv profili tələb olunur. Hesabat icazəsi düzəliş hüququ yaratmır.

- `GET /api/v1/restaurants/{restaurantId}/orders/{orderId}/closed-sale-corrections`
  yalnız düzəldilə bilən sətirləri və qalan sayları verir. Yalnız vaxtında
  qeydə alınmış satış ofisiantı, dərəcə və bağlanış nüsxəsi olan sətirlər
  qəbul edilir. Köhnə məlumatsız satışdan cari faiz hesablanmır.
- Eyni yola `POST`: `requestId`, `orderItemId`, `quantity`,
  `expectedRemainingQuantity`, `kind` (`wrong-sale` / `duplicate-sale`)
  və `reason`. Müştəri qiymət, faiz, vaxt, ofisiant və ya məbləğ seçmir.
- Eyni müəllif, əməliyyat və body eyni nəticəni qaytarır. Qalan say dəyişib,
  UUID başqa body-də işlənib və ya nüsxə uyğunsuzdursa 409 qaytarılır.
  Bilinməyən cavabda yeni UUID yaratmadan eyni yolun
  `/by-request/{requestId}` hissəsi oxunur.
- Pul fərqi saxlanmış sətir qiyməti × düzəldilən say; xidmət faizi fərqi
  həmin fərq × təqdimat anındakı faiz / 100. İstifadəçi və masa kilidində
  ayrıca düzəliş və audit birlikdə saxlanır. Səbəb daxili əməliyyat
  qəbzindədir; maliyyə hesabatında kateqoriya göstərilir.

## Hesabat

Mövcud owner/platform `reports` və `reports/export` yollarında
`Kind=sales-corrections` ayrıca mənfi sətirləri göstərir. Platforma
mövcud restoran kontekstini seçməlidir. `SalesWaiterId`,
`TableSessionId`, `OrderId` və `DataRestaurantId` mövcud oxuma
sərhədlərində qəbul edilir. Ödəniş üsulu və qeydçi seçiləndə düzəliş
ilkin satışla eyni qəbz uyğunluğuna tabedir. Hər iki filtr bir qəbzə
uyğun gəlməlidir; test ödəniş rejimi qəbul edilmir.

Sətir ilkin hesab/sifariş ID-sinə bağlanır. Seçilmiş intervalın metrikləri
`saleCorrectionCount`, `salesAdjustment`, `commissionAdjustment`-dır.
Hesab detalında məlumat tamdırsa `accountOriginalSales`,
`accountNetSales`, `accountOriginalCommission`, `accountNetCommission`
bütün aidiyyəti tarix üzrə ayrıca verilir. Tarixi məlumatsız sətir varsa
bu tam hesab yekunları uydurulmur. Qəbz filtrləri aktiv olduqda da
bütün tarix üzrə hesab yekunları göstərilmir. Mövcud satış və faiz hesabatlarında
ilkin metrik qorunur; yalnız aid interval üçün ayrıca fərq və xalis
məbləğ gəlir. İllik düzəliş 12 yerli təqvim ayını qaytarır.

Mövcud seçimin tarix semantikası qalır. Dəqiq təqvim ayını görmək üçün
ay sərhədləri xüsusi tarix intervalı ilə, hesabat günü və zonası isə
müvafiq restoranın mövcud qaydası ilə açılır. Məsələn, dekabr
120/6 qalır; yanvarda −20/−1 ayrıca düşür; hesabın cari cəmi 100/5.
Faiz sətirlərində və CSV-də kəsr qəpiyi itirilmir: 0,005 + 0,005 = 0,01.
