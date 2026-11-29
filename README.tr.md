[English](README.md) | **Türkçe**

<p align="center">
  <img src="docs/assets/banner.tr.png" alt="Payment Core: para yoktan var olmaz, yok da olmaz. Borç toplamının alacak toplamına eşit olduğu çift taraflı defter." width="100%">
</p>

<p align="center">
  <a href="https://github.com/cahitarslan/payment-core/actions/workflows/ci.yml"><img alt="CI" src="https://github.com/cahitarslan/payment-core/actions/workflows/ci.yml/badge.svg"></a>
  <a href="LICENSE"><img alt="Lisans: MIT" src="https://img.shields.io/badge/lisans-MIT-3fd49a?labelColor=0d1a16"></a>
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-3fd49a?labelColor=0d1a16&logo=dotnet&logoColor=white">
  <img alt="PostgreSQL" src="https://img.shields.io/badge/PostgreSQL-17-3fd49a?labelColor=0d1a16&logo=postgresql&logoColor=white">
  <img alt="RabbitMQ" src="https://img.shields.io/badge/RabbitMQ-MassTransit-3fd49a?labelColor=0d1a16&logo=rabbitmq&logoColor=white">
  <img alt="OpenTelemetry" src="https://img.shields.io/badge/OpenTelemetry-iz%20%2B%20metrik-3fd49a?labelColor=0d1a16&logo=opentelemetry&logoColor=white">
</p>

<p align="center">
  <a href="#canlı-demo"><b>Canlı demo</b></a> ·
  <a href="#mimari">Mimari</a> ·
  <a href="#nasıl-çalışır">Nasıl çalışır</a> ·
  <a href="#çalıştırma">Çalıştırma</a> ·
  <a href="#testler">Testler</a> ·
  <a href="https://cahitarslan.com/blog/odeme-sisteminde-para-nerede-kaybolur/">Arka plan yazısı</a>
</p>

# Payment Core

Küçük ama gerçek kurallarla çalışan bir ödeme çekirdeği. .NET 10 ve PostgreSQL ile yazıldı. Amacı, para tutan bir sistemin en zor dört problemini küçük ve okunabilir bir kod tabanında çözüp kanıtlamak:

1. **Para yoktan var olmamalı, kaybolmamalı.** Her hareket çift taraflı hesap defterine yazılır.
2. **Aynı ödeme iki kez çekilmemeli.** İstek ağ hatası yüzünden tekrar gelirse ilk cevap aynen döner.
3. **Aynı anda gelen istekler bakiyeyi eksiye düşürmemeli.** Satır kilitleri ve veritabanı kısıtları bunu garanti eder.
4. **Banka bozulduğunda para kaybolmamalı, iki kez de gitmemeli.** Para çekme önce parayı ayırır, bankayı veritabanı işleminin dışında çağırır ve güvenle yeniden denenebilir.

Bu bir simülasyondur. Gerçek kart verisi işlemez, yalnızca kendi banka simülatörüyle konuşur, PCI DSS kapsamında değildir.

Arka plan: [Ödeme sisteminde para nerelerde kaybolur? 9 senaryo, gerçek ölçüm](https://cahitarslan.com/blog/odeme-sisteminde-para-nerede-kaybolur/) yazısı, bu korumalar olmadığında neler olduğunu rakamlarla gösteriyor. O yazının deneyleri [payment-failure-lab](https://github.com/cahitarslan/payment-failure-lab) reposunda. Bu repo ise çözümleri tek bir çalışan sistemde bir araya getiriyor.

## Canlı demo

**Deneyin: [payment-core.cahitarslan.com](https://payment-core.cahitarslan.com/demo/)**

<p align="center">
  <a href="https://payment-core.cahitarslan.com/demo/"><img src="docs/assets/demo.tr.gif" alt="Canlı demonun kaydı: aynı ödeme tek idempotency anahtarıyla 20 kez gönderiliyor; para bir kez hareket ediyor, diğer 19 istek saklanan cevabı alıyor." width="800"></a>
</p>

Sayfa, arkasındaki API'ye aynı anda en fazla 50 gerçek istek gönderir ve defterin bu isteklerle ne yaptığını 3D bir sahnede gösterir. Üç senaryo var:

- **Yeniden deneme fırtınası.** Aynı ödeme tek bir idempotency anahtarıyla gelir: para bir kez hareket eder, diğer istekler saklanan cevabı alır.
- **Anahtarsız deneme.** Aynı ödeme her seferinde yeni bir anahtarla gelir: para her seferinde hareket eder. Çift çekim budur.
- **Bakiye yarışı.** Bakiyenin yalnızca dördüne yettiği farklı ödemeler aynı anda gelir: tam dördü geçer, bakiye sıfırın altına inmez.

Herhangi bir isteğe tıklayınca gerçek HTTP alışverişi görünür. Sayfadaki her rakam cevaplardan gelir; tarayıcı yalnızca onları canlandırır. Sayfanın Türkçesi sağ üstteki düğmeyle açılır.

Herkese açık kopya `PublicDemo:Enabled` ile çalışır: her ziyaretçiye ve hepsine birden istek sınırı koyar, tutarları ve istek gövdesini sınırlar, yalnızca sayfanın kullandığı uçları açar ve veriyi her gün siler. Kurulumu [`deploy/compose.yaml`](deploy/compose.yaml) dosyasındadır. Yerelde API'yi çalıştırıp `http://localhost:5253/demo/` adresini açın.

## Mimari

```mermaid
flowchart TB
    client([İstemci / demo sayfası]) -- "HTTP + Idempotency-Key" --> api[API uçları]
    api -- "tek işlem:<br>defter kaydı, tekrar koruma kaydı,<br>outbox mesajı" --> pg[(PostgreSQL)]
    pg -- "outbox yayıncısı" --> mq[[RabbitMQ]]
    mq --> consumer[Para çekme tüketicisi]
    consumer -- "havale<br>referans = para çekme kimliği" --> bank[Banka simülatörü]
    consumer -- "ikinci işlem:<br>sonuçlandır ya da geri ver" --> pg
```

Para hareket ettiren bir istek; defter kaydını, tekrar koruma kaydını ve para çekmede outbox mesajını tek bir veritabanı işleminde yazar. Veritabanı dışında bozulabilecek her şey (mesaj kuyruğu, banka) o işlemden sonra gelir ve güvenle yeniden denenebilir.

## Durum

| Parça | Durum |
|---|---|
| Çift taraflı hesap defteri, değiştirilemez kayıtlar | Hazır |
| Cüzdan açma, para yatırma, ödeme | Hazır |
| Tekrar koruması (`Idempotency-Key`) | Hazır |
| Eşzamanlılık güvenliği ve testleri | Hazır |
| İade (tam ve kısmi) | Hazır |
| Banka simülatörü üzerinden para çekme, yeniden deneme, devre kesici | Hazır |
| Outbox ve RabbitMQ (MassTransit) | Hazır |
| Gün sonu mutabakatı | Hazır |
| OpenTelemetry ile iz ve metrik | Hazır |
| İnteraktif 3D demo, payment-core.cahitarslan.com adresinde herkese açık | Hazır |

## Nasıl çalışır

### Hesap defteri

Sistemde iki tür hesap var. Cüzdanlar **borç (liability)** hesabıdır: platformun cüzdan sahibine borçlu olduğu parayı gösterir. Platformun bankadaki parası ise **varlık (asset)** hesabında durur.

| İşlem | Borç (debit) | Alacak (credit) |
|---|---|---|
| Para yatırma | Platformun banka hesabı | Müşteri cüzdanı |
| Ödeme | Ödeyen cüzdan | Alan cüzdan |
| İade | Alan cüzdan | Ödeyen cüzdan |
| Para çekme istendi | Cüzdan | Para çekme ara hesabı |
| Banka para çekmeyi onayladı | Para çekme ara hesabı | Platformun banka hesabı |
| Banka para çekmeyi reddetti | Para çekme ara hesabı | Cüzdan |

Her kayıtta borç toplamı alacak toplamına eşittir. Defter satırları yalnızca eklenir. Güncelleme ve silme denemelerini veritabanındaki bir trigger reddeder. Düzeltme gerekiyorsa ters kayıt atılır. İade tam olarak budur.

Tutarlar kuruş cinsinden tam sayı olarak tutulur (`1050` = 10,50 TL). Ondalıklı sayı hiçbir yerde kullanılmaz.

### Tekrar koruması

Para hareket ettiren her istek `Idempotency-Key` başlığı ister. Anahtarın kaydı, para hareketi ve saklanan cevap **tek bir veritabanı işleminde** yazılır:

- Aynı anahtarla tekrar gelen istek, saklanan cevabı bayt bayt aynı şekilde alır. Cevapta `Idempotent-Replayed: true` başlığı bulunur.
- Aynı anahtar farklı bir içerikle gelirse istek `422 idempotency_key_reused` ile reddedilir.
- Aynı anda gelen iki kopya istekten ikincisi birincinin bitmesini bekler, sonra onun cevabını alır.
- İlk istek hata verir ya da sunucu çökerse anahtar da geri alınır. Tekrar deneme temiz başlar.

### Eşzamanlılık

Bir ödeme, dokunduğu hesapları `SELECT ... FOR UPDATE` ile ve her zaman hesap kimliği sırasıyla kilitler. Sıra sabit olduğu için karşılıklı iki ödeme birbirini kilitleyemez (deadlock olmaz). Ek güvence olarak tablodaki `CHECK` kısıtı cüzdan bakiyesinin eksiye düşmesini veritabanı seviyesinde engeller.

### İade

`POST /payments/{id}/refunds` çekilmiş bir ödemenin tamamını ya da bir kısmını geri verir. `amount` gönderilmezse kalan tutarın tamamı iade edilir. Aynı ödemenin iadeleri aynı hesap kilitlerinde sıraya girer ve ödeme satırı ancak kilitler alındıktan sonra okunur. Bu yüzden aynı anda gelen iadelerin toplamı ödenen tutarı hiçbir zaman aşamaz. Aynı kuralı veritabanında bir `CHECK` kısıtı da uygular.

### Para çekme ve banka

Para çekme, parayı bir banka hesabına gönderir. Banka, sistemin veritabanı gibi geri alınamayan şekillerde bozulabilen tek parçasıdır. Bu yüzden banka hiçbir zaman bir veritabanı işleminin içinde çağrılmaz:

1. `POST /accounts/{id}/payouts` parayı cüzdandan ara hesaba alır, aynı işlemde outbox tablosuna bir mesaj yazar ve `202 Accepted` döner.
2. Arka plandaki bir servis mesajı RabbitMQ'ya yayınlar. Mesajı alan tüketici, para çekme kimliğini havale referansı olarak kullanıp bankayı çağırır.
3. Bankanın cevabı ikinci bir işlemde kaydedilir: para ya platformdan çıkar ya da cüzdana geri döner.

```mermaid
sequenceDiagram
    autonumber
    participant C as İstemci
    participant A as API
    participant DB as PostgreSQL
    participant Q as RabbitMQ
    participant B as Banka simülatörü
    C->>A: POST /accounts/{id}/payouts (Idempotency-Key)
    A->>DB: BEGIN · cüzdan → ara hesap · outbox mesajı · COMMIT
    A-->>C: 202 Accepted
    A->>DB: outbox yayıncısı mesajı alır
    A->>Q: PayoutRequested yayınlanır
    Q->>A: tüketici mesajı alır
    A->>B: havale (referans = para çekme kimliği), yeniden deneme + devre kesici
    B-->>A: kaydedildi ya da reddedildi
    A->>DB: BEGIN · ara hesap → banka, ya da cüzdana geri · COMMIT
```

Banka çağrısı; artan bekleme süreli ve rastgele sapmalı yeniden deneme, deneme başına ve toplam zaman aşımı, bir de devre kesiciden geçer. Havaleyi yeniden denemek güvenlidir, çünkü banka referansı tekrar koruma anahtarı olarak kullanır. En kötü durumun, yani bankanın parayı gönderip cevap verememesinin ayrı bir testi var.

Banka, bu repodaki küçük bir simülatördür (`src/PaymentCore.BankSimulator`). İstenince bozulur:

```bash
# Sıradaki havaleyi kaydet, sonra 500 dön
curl -X POST localhost:5254/admin/faults -H "Content-Type: application/json" \
  -d '{"mode":"book_then_fail","count":1}'
```

`0000` ile biten hedef hesaplar, kapalı hesap gibi reddedilir.

### Mutabakat

`GET /reconciliation?date=2026-11-28` iki şeyi kontrol eder: defter kendi içinde tutarlı mı (borç = alacak, her bakiye kendi satırlarının toplamına eşit) ve defter bankanın o günkü ekstresiyle uyuşuyor mu. Farklar türüyle raporlanır: `missing_in_ledger`, `missing_in_bank`, `amount_mismatch`, `not_completed_in_ledger`. Rapor hiçbir veriyi değiştirmez.

### İzleme

Servis; HTTP, SQL, banka istemcisi, mesajlaşma ve kendi sayaçları için OpenTelemetry izleri ve metrikleri üretir (`paymentcore.payments`, `paymentcore.refunds`, `paymentcore.payouts`, `paymentcore.idempotency.replays`, `paymentcore.outbox.published`, `paymentcore.reconciliation.discrepancies`). İz bilgisi her outbox satırıyla birlikte saklanır. Böylece tek bir iz HTTP isteğini, yayını, tüketiciyi ve banka çağrısını birlikte gösterir.

`OTEL_EXPORTER_OTLP_ENDPOINT` ayarlanmadıkça dışarıya hiçbir şey gönderilmez. İzlere yerelde bakmak için:

```bash
docker compose --profile observability up -d
OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317 dotnet run --project src/PaymentCore.Api
# http://localhost:18888 adresini açın
```

Kararların gerekçeleri ve değerlendirilen alternatifler: [docs/decisions](docs/decisions).

## Çalıştırma

Gerekenler: .NET 10 SDK ve Docker.

```bash
docker compose up -d                                  # PostgreSQL ve RabbitMQ
dotnet run --project src/PaymentCore.BankSimulator    # banka, :5254
dotnet run --project src/PaymentCore.Api -- --Database:MigrateOnStartup=true
```

API `http://localhost:5253` adresinde açılır. RabbitMQ olmadan çalıştırmak için `--Messaging:Transport=InMemory` ekleyin.

```bash
# İki cüzdan aç
curl -X POST localhost:5253/accounts -H "Content-Type: application/json" \
  -d '{"code":"alice","currency":"TRY"}'
curl -X POST localhost:5253/accounts -H "Content-Type: application/json" \
  -d '{"code":"shop","currency":"TRY"}'

# Alice'in cüzdanına 100,00 TL yatır
curl -X POST localhost:5253/accounts/{aliceId}/deposits \
  -H "Content-Type: application/json" -H "Idempotency-Key: deposit-1" \
  -d '{"amount":10000,"currency":"TRY"}'

# 25,00 TL ödeme. Aynı komutu ikinci kez çalıştırınca para tekrar çekilmez.
curl -i -X POST localhost:5253/payments \
  -H "Content-Type: application/json" -H "Idempotency-Key: order-42" \
  -d '{"payerAccountId":"{aliceId}","payeeAccountId":"{shopId}","amount":2500,"currency":"TRY","description":"order 42"}'
```

```bash
# O ödemenin 10,00 TL'sini iade et
curl -X POST localhost:5253/payments/{paymentId}/refunds \
  -H "Content-Type: application/json" -H "Idempotency-Key: refund-1" \
  -d '{"amount":1000,"reason":"damaged item"}'

# 15,00 TL'yi bir banka hesabına çek, sonra tamamlanmasını izle
curl -X POST localhost:5253/accounts/{shopId}/payouts \
  -H "Content-Type: application/json" -H "Idempotency-Key: payout-1" \
  -d '{"amount":1500,"currency":"TRY","destination":"TR330006100519786457841326"}'
curl localhost:5253/payouts/{payoutId}

# Gün sonu kontrolü
curl "localhost:5253/reconciliation"
```

Yetersiz bakiyeli ödeme hata dönmez. `status: "declined"` olarak kaydedilir, böylece denemenin izi kalır. Hata kodlarının tamamı: [docs/errors.md](docs/errors.md).

## Testler

```bash
dotnet test
```

Entegrasyon testleri gerçek PostgreSQL üzerinde çalışır. Kilitleme ve tekrar koruması veritabanı davranışı olduğu için bellek içi sahte veritabanı bir şey kanıtlamaz. Banka simülatörü bellekte çalışır ve gerçek HTTP hattı üzerinden çağrılır; yeniden deneme ve devre kesici de devrededir. Mesajlar MassTransit'in bellek içi taşıyıcısıyla gider, bu yüzden testler mesaj kuyruğu istemez. Testler varsayılan olarak Docker'da geçici bir PostgreSQL başlatır. Hazır bir sunucu kullanmak için:

```bash
PAYMENTCORE_TEST_POSTGRES="Host=localhost;Username=postgres;Password=postgres" dotnet test
```

Öne çıkan testler:

| Test | Kanıtladığı |
|---|---|
| Aynı anahtarla 20 eşzamanlı istek | Para tam bir kez çekilir, 20 cevap da aynıdır |
| 1.000 kuruşluk bakiyeye 30 eşzamanlı 100 kuruşluk ödeme | Tam 10'u geçer, 20'si reddedilir, bakiye 0 olur |
| İki cüzdan arasında 40 karşılıklı ödeme | Deadlock olmaz, toplam para değişmez |
| 5 cüzdan arasında 100 rastgele eşzamanlı ödeme | Borç = alacak, her bakiye defterden yeniden hesaplananla aynı |
| Defter satırını güncelleme ve silme | Veritabanı reddeder |
| 1.000'lik ödemeye aynı anda 10 tane 300'lük iade | Tam 3'ü geçer, 900 geri verilir, asla fazlası değil |
| Banka havaleyi kaydeder, sonra 500 döner | Yeniden deneme aynı havaleyi alır; bankada tam bir kayıt vardır |
| Banka iki çağrı boyunca kapalı | Müşteri fark etmez; para çekme tamamlanır |
| Banka tamamen kapalı | Devre açılır, çağrılar durur, para ayrılmış ve kayıtlı kalır |
| Aynı para çekme mesajı iki kez gelir | Para çekme bir kez sonuçlanır |
| Hata veren istek | Outbox'a mesaj bırakmaz; tekrar eden istek tam bir mesaj bırakır |
| Veritabanında elle değiştirilen bakiye | Mutabakat hesabı ve iki rakamı da gösterir |

## Proje yapısı

```
src/
  PaymentCore.Domain          İş kuralları. EF Core ya da ASP.NET bağımlılığı yok.
  PaymentCore.Infrastructure  EF Core, migration'lar, tekrar koruması, outbox, telemetri.
  PaymentCore.Api             Minimal API uçları, kullanım senaryoları, banka istemcisi, demo sayfası ve herkese açık demo modu.
  PaymentCore.BankSimulator   Hata üretebilen sahte banka.
tests/
  PaymentCore.UnitTests         Alan kuralları.
  PaymentCore.IntegrationTests  Gerçek PostgreSQL ile uçtan uca ve eşzamanlılık testleri.
docs/
  decisions/                  Mimari karar notları.
deploy/
  compose.yaml                Herkese açık demo: demo modundaki API ve kendi PostgreSQL'i.
```

## Lisans

[MIT](LICENSE)
