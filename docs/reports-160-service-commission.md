# #160: Ofisiant xidmət faizi

Bu paket əsas #160 hesabat düzəlişlərindən ayrı hazırlanır. Mövcud
`waiter-sales` satışları təqdimetmə tarixindən sayır; xidmət faizi hesabatı
isə hesab tam ödənib bağlandıqda yaranan məbləğləri göstərir.

## Saxlanan məlumat

İlk uğurlu təqdimetmə sifarişin tarixi satış ofisiantını, o anda qüvvədə olan
dərəcəni və təqdim edilən sətirlərin xalis satış bazasını eyni tranzaksiyada
saxlayır. İşçi dərəcəsi boş olduqda restoran dərəcəsi istifadə edilir; açıq
`0%` dəyişmir. Təqdim etməni icra edən istifadəçi satış ofisiantını əvəz
etmir. Bağlanış dərəcəni yenidən oxumur, hesabın mövcud ödəniş şərtlərini
yoxlayır və yalnız real daxilolma ilə bağlanan hesabın faiz vaxtını yazır.
Hesabatda məbləğ saxlanmış baza × saxlanmış faiz / 100 düsturu ilə çıxır.
Bu rəqəm əməkdaşa pul ödənildiyi demək deyil.

## Oxuma müqaviləsi

- `GET /api/v1/dashboard/owner/reports?Kind=waiter-commission` və
  `GET /api/v1/dashboard/platform/reports?Kind=waiter-commission`.
  Eyni yollarda `/export` CSV verir. Yeni endpoint və rol yoxdur.
- Mövcud maliyyə icazəsi və restoran sərhədi qüvvədədir. Platforma üçün
  `RestaurantId` tələb olunur; sahibkar mövcud səlahiyyətli restoran
  seçimindən istifadə edir. Menecer və digər rollara yeni icazə verilmir.
- Mövcud tarix/səhifə parametrləri, `SalesWaiterId` optional. Üsul, ilkin
  qeydçi və test ödəniş rejimi bu hesabatla qəbul edilmir. Dövr
  `commissionAccruedAt` əsasında seçilir; illik cavab 12 ay verir.
  `filterOptions.salesWaiters` restoran scope-unda faizi yaranmış tarixi
  ofisiantları verir; `paymentMethodIds` və `paymentRecorders` boşdur.
- `detail` bir dəfə hesablanmış sifarişləri göstərir. Sütunlar:
  `restaurantId`, `restaurant`, `sessionId`, `orderId`, `salesWaiterId`,
  `salesWaiter`, `servedAt`, `commissionAccruedAt`, `commissionBasis`,
  `commissionRate`, `feeAmount`. Yekunlar: `commissionOrders`,
  `commissionBasis`, `knownCommissionAmount`. Bunlar bütün uyğun
  yazılara aiddir, cari səhifəyə yox. Ayların `quantity` sahəsi sifariş
  sayıdır, `amount` sahəsi artıq yaranmış xidmət faizidir.
- Hesabat yalnız qeydə alınmış faizləri əhatə edir. Nüsxəsi olmayan köhnə
  satışlar bu cəmdə sıfır faiz kimi sayılmır, geri doldurulmur. Adi qismən
  və ya tam refund əvvəl yaranmış məbləğə toxunmur.

## İnteqrasiya və sərhədlər

Əsas hesabat və bu paket eyni başlanğıc commit-dən ayrılıb. Birləşdirəndə
hesabat kataloqu, manager dispatch-i, repository dispatch-i və EF model
snapshot-u hər iki dəyişikliyi saxlamalı, iki miqrasiya birlikdə yenidən
yoxlanmalıdır. Bu paket ayrıca köhnə ödəniş siyasətlərini dəyişdirmir.

Bağlanmış səhv və ya təkrar satış üçün hazır auditli düzəliş əməliyyatı
tapılmadı. Refund belə düzəliş deyil. Ayrı auditli hadisə və onun hansı
hesabat dövrünə aid olması müəyyənləşmədən burada mənfi qeyd yaradılmır.
