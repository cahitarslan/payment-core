# Payment Core

[English](README.md) | **Türkçe**

Küçük ama gerçek kurallarla çalışan bir ödeme çekirdeği. .NET 10 ve PostgreSQL ile yazıldı. Amacı, para tutan bir sistemin en zor üç problemini küçük ve okunabilir bir kod tabanında çözüp kanıtlamak:

1. **Para yoktan var olmamalı, kaybolmamalı.** Her hareket çift taraflı hesap defterine yazılır.
2. **Aynı ödeme iki kez çekilmemeli.** İstek ağ hatası yüzünden tekrar gelirse ilk cevap aynen döner.
3. **Aynı anda gelen istekler bakiyeyi eksiye düşürmemeli.** Satır kilitleri ve veritabanı kısıtları bunu garanti eder.

Bu bir simülasyondur. Gerçek kart verisi işlemez, gerçek bir bankaya bağlanmaz, PCI DSS kapsamında değildir.

Arka plan: [Ödeme sisteminde para nerelerde kaybolur? 9 senaryo, gerçek ölçüm](https://cahitarslan.com/blog/odeme-sisteminde-para-nerede-kaybolur/) yazısı, bu korumalar olmadığında neler olduğunu rakamlarla gösteriyor. O yazının deneyleri [payment-failure-lab](https://github.com/cahitarslan/payment-failure-lab) reposunda. Bu repo ise çözümleri tek bir çalışan sistemde bir araya getiriyor.

## Durum

| Parça | Durum |
|---|---|
| Çift taraflı hesap defteri, değiştirilemez kayıtlar | Hazır |
| Cüzdan açma, para yatırma, ödeme | Hazır |
| Tekrar koruması (`Idempotency-Key`) | Hazır |
| Eşzamanlılık güvenliği ve testleri | Hazır |
| İade (tam ve kısmi) | Planlandı |
| Outbox ve RabbitMQ (MassTransit) | Planlandı |
| Banka simülatörü, yeniden deneme, devre kesici | Planlandı |
| Gün sonu mutabakatı | Planlandı |
| OpenTelemetry ile izleme | Planlandı |

## Nasıl çalışır

### Hesap defteri

Sistemde iki tür hesap var. Cüzdanlar **borç (liability)** hesabıdır: platformun cüzdan sahibine borçlu olduğu parayı gösterir. Platformun bankadaki parası ise **varlık (asset)** hesabında durur.

| İşlem | Borç (debit) | Alacak (credit) |
|---|---|---|
| Para yatırma | Platformun banka hesabı | Müşteri cüzdanı |
| Ödeme | Ödeyen cüzdan | Alan cüzdan |

Her kayıtta borç toplamı alacak toplamına eşittir. Defter satırları yalnızca eklenir. Güncelleme ve silme denemelerini veritabanındaki bir trigger reddeder. Düzeltme gerekiyorsa ters kayıt atılır.

Tutarlar kuruş cinsinden tam sayı olarak tutulur (`1050` = 10,50 TL). Ondalıklı sayı hiçbir yerde kullanılmaz.

### Tekrar koruması

`POST /payments` ve para yatırma istekleri `Idempotency-Key` başlığı ister. Anahtarın kaydı, para hareketi ve saklanan cevap **tek bir veritabanı işleminde** yazılır:

- Aynı anahtarla tekrar gelen istek, saklanan cevabı bayt bayt aynı şekilde alır. Cevapta `Idempotent-Replayed: true` başlığı bulunur.
- Aynı anahtar farklı bir içerikle gelirse istek `422 idempotency_key_reused` ile reddedilir.
- Aynı anda gelen iki kopya istekten ikincisi birincinin bitmesini bekler, sonra onun cevabını alır.
- İlk istek hata verir ya da sunucu çökerse anahtar da geri alınır. Tekrar deneme temiz başlar.

### Eşzamanlılık

Bir ödeme, dokunduğu hesapları `SELECT ... FOR UPDATE` ile ve her zaman hesap kimliği sırasıyla kilitler. Sıra sabit olduğu için karşılıklı iki ödeme birbirini kilitleyemez (deadlock olmaz). Ek güvence olarak tablodaki `CHECK` kısıtı cüzdan bakiyesinin eksiye düşmesini veritabanı seviyesinde engeller.

Kararların gerekçeleri ve değerlendirilen alternatifler: [docs/decisions](docs/decisions).

## Çalıştırma

Gerekenler: .NET 10 SDK ve Docker.

```bash
docker compose up -d
dotnet run --project src/PaymentCore.Api -- --Database:MigrateOnStartup=true
```

API `http://localhost:5253` adresinde açılır.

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

Yetersiz bakiyeli ödeme hata dönmez. `status: "declined"` olarak kaydedilir, böylece denemenin izi kalır. Hata kodlarının tamamı: [docs/errors.md](docs/errors.md).

## Testler

```bash
dotnet test
```

Entegrasyon testleri gerçek PostgreSQL üzerinde çalışır. Kilitleme ve tekrar koruması veritabanı davranışı olduğu için bellek içi sahte veritabanı bir şey kanıtlamaz. Testler varsayılan olarak Docker'da geçici bir PostgreSQL başlatır. Hazır bir sunucu kullanmak için:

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

## Proje yapısı

```
src/
  PaymentCore.Domain          İş kuralları. EF Core ya da ASP.NET bağımlılığı yok.
  PaymentCore.Infrastructure  EF Core, migration'lar, tekrar koruması.
  PaymentCore.Api             Minimal API uçları ve kullanım senaryoları.
tests/
  PaymentCore.UnitTests         Alan kuralları.
  PaymentCore.IntegrationTests  Gerçek PostgreSQL ile uçtan uca ve eşzamanlılık testleri.
docs/
  decisions/                  Mimari karar notları.
```

## Lisans

[MIT](LICENSE)
