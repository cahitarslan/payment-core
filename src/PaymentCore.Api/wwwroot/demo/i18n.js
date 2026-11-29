// All visible text of the demo page, in English and Turkish.
// Functions receive numbers that came from real API responses and a money formatter.

export const TEXT = {
  en: {
    pageTitle: "Payment Core · live demo",
    tag: "Live demo",
    source: "Source",
    title: n => `Hit a real payment API with <em>${n} requests at once</em>`,
    lead: "Retries, double taps and race conditions are where payment systems lose money. Pick a scenario, send real requests to the API behind this page and watch what the ledger does. Every number here comes from an HTTP response.",
    scenarioLabel: "Scenario",
    scenarios: {
      retry: {
        name: "Retry storm",
        desc: n => `The network stalls and the app retries the same payment. All ${n} requests carry one idempotency key.`,
        expect: "Expected: the money moves once.",
      },
      nokey: {
        name: "No idempotency key",
        desc: n => `The same payment ${n} times, but every retry carries a new key, so the server cannot tell they are one.`,
        expect: "Expected: double charges.",
      },
      race: {
        name: "Race for the balance",
        desc: n => `${n} different payments of 25.00 at the same moment, against a balance of only 100.00.`,
        expect: "Expected: exactly 4 go through and the balance never goes below zero.",
      },
    },
    countLabel: "Requests",
    speedLabel: "Animation speed",
    send: n => `Send ${n} requests`,
    busy: "Running...",
    hint: "Drag to rotate · scroll to zoom · click a request",
    stations: {
      client: "Customer app", gate: "Idempotency gate", gateOff: "No key to check",
      ledger: "Ledger", lock: "Row lock", stored: "Stored answer", payer: "Customer", payee: "Shop",
    },
    stats: { sent: "Requests", moved: "Money moved", replayed: "Stored answers", declined: "Declined", payer: "Customer balance", payee: "Shop balance" },
    idle: "Pick a scenario and press Send. Each run opens two fresh wallets.",
    preparing: "Opening two wallets and funding the customer...",
    running: n => `Sending ${n} requests at the same moment...`,
    verdict: {
      retry: ({ moved, replayed, sent }, money) => moved === 1
        ? `${sent} requests, the money moved once. The other ${replayed} got the first one's stored answer, marked Idempotent-Replayed. The customer paid ${money(2500)}, not ${money(2500 * sent)}.`
        : `${sent} requests, the money moved ${moved} times and ${replayed} got a stored answer.`,
      nokey: ({ moved, declined, sent }, money) =>
        `Every request carried a new key, so the server saw ${sent} separate payments: the money moved ${moved} times${declined ? ` and ${declined} were declined for lack of funds` : ""}. The customer was charged ${money(2500 * moved)} for one order. This is a double charge.`,
      race: ({ moved, declined }, money, payer) =>
        `${moved} payments went through and ${declined} were declined. The balance stopped at ${money(payer)}, never below zero: each payment locks the customer's account row before it reads the balance.`,
    },
    rateLimited: s => `The public demo allows a limited number of requests per visitor. Try again in ${s} seconds.`,
    failed: "The API did not answer. Try again in a moment.",
    noWebgl: "3D view unavailable in this browser. The requests and results below are still real.",
    inspector: "Request inspector",
    inspectorEmpty: "Click a request in the scene or in the list to see the exact HTTP exchange.",
    logTitle: "Responses",
    logHead: ["#", "HTTP", "Outcome", "Time"],
    outcome: { moved: "money moved", replayed: "stored answer", declined: "declined", error: "error", limited: "rate limited" },
    howTitle: "Why it holds",
    how: [
      { title: "One transaction", body: "The key claim, the ledger entry and the stored response commit together. A retry finds the stored answer, or runs from scratch if the first attempt failed.", link: "docs/decisions/0002-idempotency-in-the-same-transaction.md" },
      { title: "Locks in id order", body: "A payment locks both account rows, always in the same order, before it reads a balance. Two payments never deadlock and money is never spent twice.", link: "docs/decisions/0003-pessimistic-locks-in-id-order.md" },
      { title: "Append-only ledger", body: "Every payment is a balanced journal entry: a debit and a credit of the same amount. The database refuses to edit or delete history.", link: "docs/decisions/0001-double-entry-ledger.md" },
    ],
    readDecision: "Read the decision",
    footer: "A simulation: no real money and no card data. Demo data is wiped every day at 04:00 Istanbul time, and requests are rate limited per visitor.",
    footerLinks: { repo: "Source on GitHub", license: "MIT license" },
  },
  tr: {
    pageTitle: "Payment Core · canlı demo",
    tag: "Canlı demo",
    source: "Kaynak",
    title: n => `Gerçek bir ödeme API'sine <em>aynı anda ${n} istek</em> gönderin`,
    lead: "Ödeme sistemleri parayı yeniden denemelerde, çift tıklamalarda ve yarış durumlarında kaybeder. Bir senaryo seçin, bu sayfanın arkasındaki API'ye gerçek istekler gönderin ve defterin ne yaptığını izleyin. Buradaki her rakam bir HTTP cevabından gelir.",
    scenarioLabel: "Senaryo",
    scenarios: {
      retry: {
        name: "Yeniden deneme fırtınası",
        desc: n => `Bağlantı takılır, uygulama aynı ödemeyi yeniden dener. ${n} isteğin hepsi aynı idempotency anahtarını taşır.`,
        expect: "Beklenen: para bir kez hareket eder.",
      },
      nokey: {
        name: "Anahtarsız deneme",
        desc: n => `Aynı ödeme ${n} kez gelir ama her deneme yeni bir anahtar taşır. Sunucu bunların tek ödeme olduğunu bilemez.`,
        expect: "Beklenen: çift çekim.",
      },
      race: {
        name: "Bakiye yarışı",
        desc: n => `Aynı anda ${n} farklı ödeme, her biri 25,00 TL. Müşterinin bakiyesi yalnızca 100,00 TL.`,
        expect: "Beklenen: tam 4 ödeme geçer, bakiye sıfırın altına inmez.",
      },
    },
    countLabel: "İstek sayısı",
    speedLabel: "Animasyon hızı",
    send: n => `${n} istek gönder`,
    busy: "Çalışıyor...",
    hint: "Döndürmek için sürükleyin · yakınlaştırmak için kaydırın · bir isteğe tıklayın",
    stations: {
      client: "Müşteri uygulaması", gate: "Idempotency kapısı", gateOff: "Bakılacak anahtar yok",
      ledger: "Defter", lock: "Satır kilidi", stored: "Saklanan cevap", payer: "Müşteri", payee: "Mağaza",
    },
    stats: { sent: "İstek", moved: "Para hareketi", replayed: "Saklanan cevap", declined: "Reddedilen", payer: "Müşteri bakiyesi", payee: "Mağaza bakiyesi" },
    idle: "Bir senaryo seçip Gönder'e basın. Her deneme iki yeni cüzdan açar.",
    preparing: "İki cüzdan açılıyor, müşteriye para yatırılıyor...",
    running: n => `${n} istek aynı anda gönderiliyor...`,
    verdict: {
      retry: ({ moved, replayed, sent }, money) => moved === 1
        ? `${sent} istek geldi, para bir kez hareket etti. Diğer ${replayed} istek, ilkinin saklanan cevabını Idempotent-Replayed işaretiyle aldı. Müşteri ${money(2500 * sent)} değil ${money(2500)} ödedi.`
        : `${sent} istek geldi, para ${moved} kez hareket etti, ${replayed} istek saklanan cevabı aldı.`,
      nokey: ({ moved, declined, sent }, money) =>
        `Her istek yeni bir anahtar taşıdığı için sunucu ${sent} ayrı ödeme gördü: para ${moved} kez hareket etti${declined ? `, ${declined} istek bakiye yetmediği için reddedildi` : ""}. Müşteriden tek sipariş için ${money(2500 * moved)} çekildi. Çift çekim budur.`,
      race: ({ moved, declined }, money, payer) =>
        `${moved} ödeme geçti, ${declined} ödeme reddedildi. Bakiye ${money(payer)} olarak kaldı, sıfırın altına inmedi: her ödeme bakiyeyi okumadan önce müşterinin hesap satırını kilitler.`,
    },
    rateLimited: s => `Herkese açık demo, ziyaretçi başına sınırlı sayıda isteğe izin verir. ${s} saniye sonra yeniden deneyin.`,
    failed: "API cevap vermedi. Biraz sonra yeniden deneyin.",
    noWebgl: "Bu tarayıcıda 3D görünüm açılamadı. Aşağıdaki istekler ve sonuçlar yine gerçek.",
    inspector: "İstek inceleyici",
    inspectorEmpty: "Gerçek HTTP alışverişini görmek için sahnedeki ya da listedeki bir isteğe tıklayın.",
    logTitle: "Cevaplar",
    logHead: ["#", "HTTP", "Sonuç", "Süre"],
    outcome: { moved: "para hareketi", replayed: "saklanan cevap", declined: "reddedildi", error: "hata", limited: "sınıra takıldı" },
    howTitle: "Neden dayanıyor",
    how: [
      { title: "Tek işlem", body: "Anahtarın alınması, defter kaydı ve saklanan cevap birlikte kaydedilir. Yeniden deneme ya saklanan cevabı bulur ya da ilk deneme başarısızsa işi baştan yapar.", link: "docs/decisions/0002-idempotency-in-the-same-transaction.md" },
      { title: "Sıralı kilitler", body: "Ödeme, bakiyeyi okumadan önce iki hesap satırını her zaman aynı sırayla kilitler. İki ödeme birbirini kilitlemez, para iki kez harcanmaz.", link: "docs/decisions/0003-pessimistic-locks-in-id-order.md" },
      { title: "Yalnız eklenen defter", body: "Her ödeme dengeli bir yevmiye kaydıdır: aynı tutarda bir borç ve bir alacak. Veritabanı geçmişin değiştirilmesini ya da silinmesini reddeder.", link: "docs/decisions/0001-double-entry-ledger.md" },
    ],
    readDecision: "Kararı okuyun",
    footer: "Bu bir simülasyondur: gerçek para ve kart verisi yoktur. Demo verisi her gün saat 04:00'te (İstanbul) silinir, istekler ziyaretçi başına sınırlıdır.",
    footerLinks: { repo: "GitHub'da kaynak kod", license: "MIT lisansı" },
  },
};
