# Planwright — .NET Planlama Çözücüsü Tasarımı (v0: kanıt sürümü)

**Tarih:** 2026-12-09
**Durum:** Onaylandı (2026-12-09)
**Çalışma adı:** Planwright (NuGet'te 2026-12-09 itibarıyla boş; marka araması yapılmadı)

---

## 1. Amaç ve neden

**Neden:** Geliştirici (tek kişi) teknik olarak zor, yapmaktan keyif alacağı bir ürün istiyor: optimizasyon / sezgisel arama / genetik algoritma alanında. Gelir potansiyeli olmalı ama ilk hedef değil; ürün ücretsiz yayınlanabilir.

**Ne:** Geliştiricinin kuralları C# ile yazdığı, çözücünün en iyi planı bulduğu açık kaynak bir .NET kütüphanesi. Java dünyasındaki Timefold'un (eski OptaPlanner) .NET'te karşılığı yok; Google OR-Tools .NET'te çalışıyor ama kuralların matematiksel modele çevrilmesini istiyor.

**v0'ın tek sorusu:** Vardiya çizelgeleme probleminde, herkese açık kıyaslama verisinde, OR-Tools CP-SAT'a kalite olarak yakın ve kullanım olarak belirgin kolay bir çözücü yazabiliyor muyuz? Cevap evetse yayınlarız; hayırsa nedenini ölçülmüş olarak biliriz.

## 2. Hedefler, hedef olmayanlar, anti-hedefler

**Hedefler (v0)**
- Kuralların C# lambda'larıyla, okunabilir biçimde tanımlanması.
- Artımlı puanlama: bir hamlede yalnızca etkilenen kısım yeniden hesaplanır.
- Yerel arama ile iyileştirme; tohum (seed) verildiğinde tekrarlanabilir sonuç.
- Sonucun gerekçesi: hangi kural nerede, kaç puan çiğnendi.
- Vardiya çizelgeleme örneği ve OR-Tools ile dürüst kıyaslama.

**Hedef olmayanlar (v0)**
- Araç rotalama ve sıralı (liste) değişkenler.
- Genetik/memetik katman (v0 sonrası ilk aday; bkz. §9).
- Çok iş parçacıklı arama, dağıtık çözüm.
- Keyfi çoklu birleştirmeli (join) kural akışları.
- Hazır servis/API, arayüz, Python sürümü, lisans/satış altyapısı.

**Anti-hedefler**
- Ölçülmemiş performans iddiası. Kıyaslama sonucu ne çıkarsa o yayınlanır.
- Artımlı puanın sessizce yanlış olması (en tehlikeli hata türü; bkz. §6).
- Kütüphanenin stdout/log yazması, ağa çıkması, telemetri.
- Stub / `NotImplementedException` ile tamamlanmış görüntüsü.

## 3. Yaklaşımlar

Belirleyici karar, kuralların nasıl tanımlanıp nasıl puanlandığı.

| Yaklaşım | Özet | Değerlendirme |
|---|---|---|
| A. Tam kural akışları (Timefold tarzı) | `ForEach().Join().GroupBy().Penalize()` zincirleri; arkada tam artımlı bir ağ | En güçlü ve en zarif. Motoru aylar sürer; v0'ın "3–4 haftada kanıt" hedefine sığmaz. |
| B. Serbest puan fonksiyonu | Kullanıcı `Score Calculate(solution)` yazar; her hamlede tümü yeniden hesaplanır | Bir günde yazılır. Her hamle O(n)–O(n²); çözücü yavaş kalır ve OR-Tools karşısında şansı olmaz. |
| **C. Üç kural şekli, grup bazlı artımlı (seçildi)** | Yalnızca üç şekil: tek varlık, aynı anahtarı paylaşan çiftler, anahtara göre gruplar. Hamlede yalnızca etkilenen varlık/kova/grup yeniden hesaplanır | Vardiya kurallarının büyük çoğunluğunu karşılar; 3–4 haftada yapılabilir; hamle maliyeti O(grup boyutu). A'nın alt kümesidir: API ileride A'ya kırmadan genişler. |

**Seçim: C** (benim çağrım; geliştirici "nasıl"ı bana bıraktı). Gerekçe: kanıt sürümü için yeterince hızlı ve yeterince ifade gücü olan en küçük tasarım.

## 4. Kullanıcının göreceği API (hedef tasarım)

```csharp
public sealed class Shift               // planlama varlığı
{
    public required DateOnly Day { get; init; }
    public required ShiftType Type { get; init; }
    public required string RequiredSkill { get; init; }
    public Employee Employee { get; set; } = null!;   // planlama değişkeni
}

var model = PlanningModel.For<Shift, Employee>(
        variable: s => s.Employee,
        entities: shifts,
        values: employees)
    .Pin(s => s.IsLocked)                                    // isteğe bağlı: kilitli atamalar
    .Constraints(c =>
    {
        // 1) Tek varlık
        c.ForEach("Skill mismatch")
            .Where(s => !s.Employee.Skills.Contains(s.RequiredSkill))
            .Penalize(HardSoftScore.OfHard(1));

        // 2) Aynı anahtarı paylaşan çiftler
        c.ForEachPair("Overlapping shifts", key: s => s.Employee)
            .Where((a, b) => a.Day == b.Day)
            .Penalize(HardSoftScore.OfHard(1));

        // 3) Gruplar
        c.ForEachGroup("Max 5 shifts per week", key: s => (s.Employee, Week: WeekOf(s.Day)))
            .Penalize(g => HardSoftScore.OfHard(Math.Max(0, g.Count - 5)));

        c.ForEachGroup("Fair distribution", key: s => s.Employee)
            .IncludingKeys(employees)                        // hiç vardiyası olmayan da grup sayılır
            .Penalize(g => HardSoftScore.OfSoft(g.Count * g.Count));
    });

var result = Solver.Create(model)
    .WithSeed(42)
    .TerminateAfter(TimeSpan.FromSeconds(30))
    .Solve(cancellationToken);

Console.WriteLine(result.Score);                 // 0hard/-128soft
foreach (var m in result.Explanation.Matches.Where(m => m.Score.Hard < 0)) { /* ... */ }
```

Kurallar:
- `Penalize` puanı düşürür; `Reward` yükseltir. Sabit ağırlık veya fonksiyon alır.
- Kural fonksiyonları **saf** olmalı: yalnızca kendilerine verilen varlık(lar)a ve değişmeyen verilere bakar. Bu, artımlı puanın doğruluk şartıdır ve belgelenir.
- Anahtar (`key`) planlama değişkenine de sabit alanlara da bağlı olabilir.
- `IncludingKeys`: gruba hiç varlık düşmese bile o anahtar için grup (boş) değerlendirilir. Eksik kadro (under-cover) gibi kurallar bunsuz yazılamaz.
- **Sıralı gruplar:** `ForEachGroup(name, key, orderBy: s => s.Day)` üyeleri sıralı verir. Grup nesnesi `Key`, `Count`, sıralı üye listesi ve küçük bir yardımcı sunar: `g.Runs(s => koşul)` ardışık üyelerden oluşan dizileri (başlangıç, uzunluk) döndürür. Ardışık gün, hafta sonu ve yasak vardiya sırası kuralları bununla yazılır. `orderBy` verilmezse üye sırası varlık indeksine göredir (hash sırasına asla bağlı değildir).
- Çiftlerde argüman sırası kanoniktir: varlık indeksi küçük olan `a`'dır. Varlık kimliği referans/indeks ile belirlenir, kullanıcının `Equals`'ı ile değil.
- **Komşuluk ipucu (isteğe bağlı):** `.Sequence(row: s => s.Employee, order: s => s.Day)` modele satır/sıra yapısını bildirir ve blok hamlelerini açar (§5.2). Burada `row` ve `order` sabit alanlara bağlı olmalıdır.
- v0 sınırı: tek varlık sınıfı, varlık başına tek değişken, değişken her zaman atanmış (null yok; "izinli" gibi durumlar açık bir değerle modellenir).
- Çözüm sırasında kullanıcının varlık nesneleri değiştirilir; `Solve` döndüğünde en iyi bulunan atama nesnelere yazılmıştır.

## 5. Mimari

```
Planwright/
  src/Planwright/
    Model/        PlanningModel, değişken erişimi (derlenmiş getter/setter), pin
    Score/        HardSoftScore (long hard, long soft; sözlük sıralı karşılaştırma)
    Constraints/  ConstraintBuilder, üç kural şekli, artımlı puan motoru
    Search/       başlangıç kurucu, hamleler, kabul ölçütleri, sonlandırma, RNG
    Explain/      ScoreExplanation, ConstraintMatch
  tests/Planwright.Tests/
  benchmarks/Planwright.Benchmarks/   veri okuyucu, bizim model, OR-Tools modeli, koşucu
  samples/ShiftRostering/
```

**Hedef çerçeveler:** `net8.0;net10.0`. Çalışma zamanı bağımlılığı yok. OR-Tools yalnızca benchmarks projesinde.

### 5.1 Artımlı puan motoru

Her kural kendi durumunu tutar:

| Şekil | Tutulan durum | Bir varlığın değişkeni değişince |
|---|---|---|
| ForEach | varlık → katkı | o varlığın katkısı çıkarılır, yeniden hesaplanır, eklenir |
| ForEachPair | anahtar → kova; (a,b) → katkı | eski kovadaki çiftleri çıkarılır; yeni kovadaki her üyeyle çift yeniden değerlendirilir |
| ForEachGroup | anahtar → üye listesi; anahtar → katkı | eski ve yeni anahtarın grupları yeniden hesaplanır (anahtar aynıysa tek grup) |

Protokol: `BeforeChange(entity)` (katkıları geri al) → değişken atanır → `AfterChange(entity)` (katkıları ekle). Toplam puan, tüm kuralların katkı toplamıdır ve O(1)'de okunur. Çiftler sırasızdır: (a,b) bir kez sayılır, a≠b.

Sabit alana bağlı anahtarlarda (ör. `key: s => s.Day`) üyelik değişmez ama grubun puanı üyelerin değişkenine bağlı olabilir; bu yüzden değişen varlığın grubu her durumda yeniden hesaplanır.

Başlangıç kurucu sırasında henüz atanmamış varlıklar puana girmez. En iyi çözüm geri yüklendikten sonra motor durumu ve gerekçe o çözüm için yeniden kurulur.

Bilinen maliyet: sıralı grup kuralları hamle başına O(grup boyutu) çalışır (bir çalışanın tüm günleri). Karar kümesindeki ufuklar için kabul edilir; uzun ufuklarda (ör. 52 hafta) darboğaz olursa raporda belirtilir.

### 5.2 Arama

1. **Başlangıç kurucu:** varlıklar sırayla alınır; her biri için puanı en iyi yapan değer seçilir (first-fit). Kilitli varlıklara dokunulmaz.
2. **Yerel arama:** her adımda rastgele bir hamle seçilir, artımlı puan farkı alınır, kabul ölçütüne sorulur; reddedilirse hamle geri alınır.
   - Hamle, bir ya da daha çok (varlık, yeni değer) atamasından oluşur; atamalar sırayla uygulanır ve tersten geri alınır.
   - Temel hamleler: `ChangeMove` (bir varlığa başka değer), `SwapMove` (iki varlığın değerlerini değiştir).
   - Blok hamleleri (model `.Sequence(...)` bildirdiyse): `BlockSwapMove` (iki satır arasında aynı ardışık aralığı değiştir), `BlockChangeMove` (bir satırda ardışık aralığa tek değer ata). Gerekçe: ardışık gün ve en az izin gibi kesin kurallarda tek hücrelik hamleler, uygun bir çizelgeden diğerine ancak uygunsuz durumlardan geçerek gidebilir; kabul ölçütü bunu reddeder ve arama kilitlenir.
   - Kıyaslamada uygunluk sağlanamıyorsa yeni bileşik hamle eklemek uygulayıcının yetkisindedir; eklenen her hamle raporda belirtilir.
   - Kabul ölçütleri: **Late Acceptance** (varsayılan; tek parametre, sağlam), **Tabu**, **Simulated Annealing**.
3. **En iyi çözüm:** değişken atamalarının dizisi olarak saklanır (nesneler kopyalanmaz); sonunda nesnelere geri yazılır.

**Sonlandırma:** süre, adım sayısı, iyileşmesiz adım sayısı, hedef puana ulaşma, `CancellationToken`. En az biri zorunlu.

**Tekrarlanabilirlik:** Kendi PRNG'miz (xoshiro256**), .NET sürümünden bağımsız. Aynı model + aynı tohum + **adım sınırı** → bit düzeyinde aynı sonuç. Süre sınırında aynı yol izlenir ama durulan nokta makineye göre değişir; bu belgelenir. v0 tek iş parçacıklı.

### 5.3 Gerekçe

`result.Explanation`: kural başına toplam puan; her eşleşme için kural adı, ilgili varlık(lar)/grup anahtarı ve puan; varlık başına toplam (o varlık kaç puana mal oluyor). Motorun zaten tuttuğu durumdan üretilir, ek hesap gerekmez.

### 5.4 Hata davranışı

- Geçersiz model (boş değer listesi, kuralsız model, sonlandırma verilmemiş, aynı adla iki kural) → `Solve` öncesi açıklayıcı `ArgumentException`/`InvalidOperationException`.
- Boş varlık listesi → geçerli, boş sonuç, puan sıfır.
- Tüm varlıklar kilitli → arama yapılmaz, mevcut puan döner.
- Kural fonksiyonu exception atarsa → kural adıyla sarılır ve yukarı fırlatılır; varlıklar son tutarlı duruma (en iyi çözüme) getirilir.
- Puan taşması → `checked` aritmetik; `OverflowException` kural adıyla.
- İptal → o ana kadarki en iyi çözüm döner, `result.Status = Cancelled`.

## 6. Doğruluk stratejisi

Artımlı puan motoru bu ürünün en riskli parçasıdır: yanlışsa çözücü yanlış hedefe optimize eder ve bunu kimse fark etmez.

- **Baştan hesap doğrulayıcı:** Aynı kuralları artımsız, sıfırdan değerlendiren ayrı ve basit bir kod yolu. Testlerde ve `WithFullAssert()` modunda her adımdan sonra artımlı puan = baştan puan kontrol edilir; fark varsa kural adıyla exception.
- **Rastgele hamle testleri:** Tohumlu rastgele modeller ve binlerce rastgele hamle/geri alma dizisi; her adımda eşitlik kontrolü. Üç kural şeklinin her biri ve birlikte.
- **Geri alma testi:** hamle + geri alma → puan ve iç durum başlangıçla aynı.
- **Tekrarlanabilirlik testi:** aynı tohum + adım sınırı → aynı atama dizisi, iki çalıştırmada.
- **Küçük örneklerde kaba kuvvet:** ≤ 8 varlıklı modellerde tüm atamalar denenir; çözücü yeterli adımda optimumu bulur.
- Birim testleri: puan karşılaştırma, her kabul ölçütü, her sonlandırma, kilitli varlıklar, `IncludingKeys` boş grup, hata davranışları (§5.4).

## 7. Kıyaslama

- **Veri:** "Nurse Rostering Benchmark Instances" (Instance1–24), `http://www.schedulingbenchmarks.org/nrp/` — 2026-12-09'da erişim doğrulandı. Metin biçimi (`data/InstanceN.txt`) ve en iyi bilinen sonuçlar sitede yayınlı. Sitede lisans/kullanım şartı belirtilmiyor; bu yüzden veri dosyaları **repoya konmaz**, yerelde `benchmarks/data/` altına indirilir (git-ignore). Raporda kaynak olarak Burke & Curtois (2014, EJOR 237(1)) gösterilir. Erişilemez olursa yedek INRC-I (2010).
- **Karar kümesinin boyutları (siteden):** Örnek 1–10: 2–4 hafta, 8–40 çalışan, 1–5 vardiya türü. En iyi bilinen sonuçlar sırasıyla: 607, 828, 1001, 1716, 1143, 1950, 1056, 1300, 439, 4631.
- **Problem tanımı (siteden):** Kesin kurallar: günde en çok bir vardiya; yasak vardiya sırası; tür başına en çok vardiya; en çok/en az toplam dakika; en çok ardışık vardiya; en az ardışık vardiya; en az ardışık izin günü; en çok çalışılan hafta sonu; sabit izin günleri. Esnek kurallar: vardiya isteği (on/off) ağırlıkları; kadro eksik/fazla ağırlıkları. Dönem sınırı varsayımları sitedeki tanıma birebir uyar (ör. en çok ardışık vardiya için dönem öncesi/sonrası izin; en az ardışık vardiya ve en az izin için dönem öncesi/sonrası sınırsız dizi).
- **Modelleme:** Bu veri setinde varlık (çalışan, gün) hücresidir; değişken vardiya türüdür ve "izinli" açık bir değerdir. Sabit izin günleri `Pin` ile, kadro ihtiyacı (gün, vardiya) anahtarlı `IncludingKeys` grubu ile, ardışıklık kuralları çalışan anahtarlı sıralı gruplarla yazılır. §4'teki örnek (vardiya → çalışan) aynı motorun başka bir modellemesidir.
- **Rakip:** Aynı örnekler için C# ile yazılmış Google OR-Tools CP-SAT modeli.
- **Karar kümesi:** setin ilk 10 örneği. 11–24 isteğe bağlı olarak raporlanır, kararı etkilemez. Karar kümesindeki bir örnek üç kural şekliyle ifade edilemiyorsa atlanmaz; 1. şartı bozar.
- **Ölçülenler:** eşit duvar saati sınırlarında (10 sn, 60 sn, 300 sn) ulaşılan puan ve en iyi bilinene yüzde uzaklık; uygun (hard = 0) çözüme ulaşma süresi; model kodu satır sayısı. Makine bilgisi raporda yer alır. Her ölçüm 5 tohumla tekrarlanır; örnek başına **medyan** alınır; süre sonunda uygunsuz kalan tohum "uygunsuz" sayılır.
- **CP-SAT iş parçacığı:** Kararı belirleyen karşılaştırma CP-SAT'ın **tek işçiyle** (`num_workers = 1`) çalıştığı ölçümdür, çünkü v0 tek iş parçacıklıdır. Tüm çekirdeklerle CP-SAT sonucu da aynı tabloda, aynı görünürlükte raporlanır.
- **Satır sayımı:** İki tarafta da yalnızca model tanımı ve o model için yazılan yardımcı fonksiyonlar sayılır. Veri okuyucu, ortak veri sınıfları, boş satırlar, yorumlar ve `using` satırları sayılmaz. Kütüphanelerin kendi yardımcıları (bizim `Runs`, OR-Tools'un hazır kısıtları) sayılmaz.
- **Geç/kal ölçütü (ölçümden önce yazıldı, hipotez):**
  1. Karar kümesindeki her örnekte, 300 saniyede 5 tohumun 5'i de uygun çözüm buluyor.
  2. Karar kümesindeki 10 örneğin en az 8'inde, 60 saniyedeki medyan uzaklığımız CP-SAT'ın (tek işçi) uzaklığından en fazla 10 yüzde puanı kötü.
  3. Model kodumuz CP-SAT modelinin en fazla yarısı kadar satır.
  Üçü de sağlanırsa yayın aşamasına geçilir. Sağlanmazsa sonuç ve nedenleri yazılır; devam kararı geliştiricinindir.
- Yedek veri setine (INRC-I) geçilirse en iyi bilinen değerler sıfır olabildiği için yüzde uzaklık tanımsızdır; ölçüt ölçümden önce yeniden yazılır ve geliştiriciye onaylatılır.
- Sonuç iyi de kötü de olsa `docs/benchmarks.md` olarak yazılır.

## 8. Aşamalar

| # | Aşama | Çıktı |
|---|---|---|
| 1 | Temel | Repo, solution, CI, `HardSoftScore`, model ve değişken erişimi |
| 2 | Puan motoru | Üç kural şekli, artımlı motor, baştan hesap doğrulayıcı, rastgele hamle testleri |
| 3 | Arama | Başlangıç kurucu, hamleler, Late Acceptance, sonlandırma, PRNG, tekrarlanabilirlik |
| 4 | Gerekçe ve örnek | `ScoreExplanation`, Tabu ve Simulated Annealing, `samples/ShiftRostering` |
| 5 | Kıyaslama | Veri okuyucu, bizim model, OR-Tools modeli, rapor |
| 6 | Karar | Geç/kal değerlendirmesi |

Tahmin: 4–6 hafta (blok hamleleri ve sıralı gruplar dahil); en belirsiz kısımlar 2. aşama ve kıyaslamada uygunluğa ulaşmak.

## 9. v0 sonrası (taahhüt değil)

- **Genetik/memetik katman:** yerel aramayı mutasyon olarak kullanan popülasyon tabanlı arama; kıyaslamada yerel aramayı geçip geçmediği ölçülür. Bu tür problemlerde yerel arama genelde saf genetik algoritmadan iyi sonuç verir; katmanın değeri ölçümle gösterilmelidir.
- Çoklu varlık sınıfı ve çoklu değişken; null atanabilir değişken.
- Liste değişkenleri (araç rotalama).
- Tam kural akışları (yaklaşım A).
- Lisans: ilk public yayından önce eklenir. Niyet: şimdilik herkese ücretsiz; ileride yalnızca büyük şirketler için ücretli olabileceği ve o güne kadar çıkan sürümlerin ücretsiz kalacağı ilk günden yazılır (`reconcile-project/docs/license/LICENSE.md` taslağı uyarlanır).

## 10. Riskler

| Risk | Önlem |
|---|---|
| Artımlı puan sessizce yanlış | Baştan hesap doğrulayıcı + rastgele hamle testleri (§6) |
| OR-Tools kalitede açık ara önde | Ölçüt önceden yazılı; sonuç dürüstçe raporlanır; karar 6. aşamada |
| Üç kural şekli kıyaslama verisindeki bir kuralı ifade edemiyor | `ForEachGroup` grup üyelerinin tamamını verdiği için ardışık gün/dizi kuralları yazılabilir; yazılamayan kural çıkarsa raporda belirtilir; karar kümesindeki örnek atlanmaz, 1. şartı bozar (§7) |
| Kıyaslama verisi erişilemez olur ya da lisansı belirsiz | Erişim doğrulandı; lisans belirtilmediği için dosyalar repoya konmaz; yedek veri seti tanımlı |
| .NET topluluğunda ilgi sınırlı (Timefold'un Python sürümü tutmadı) | v0 küçük tutulur; yayın sonrası ilgi ölçülür |
| İsim çakışması | Yayından önce marka araması; isim tek yerden değiştirilebilir tutulur |

## 11. Uygulayıcıya bırakılanlar

- İç veri yapıları (kova ve grup indekslerinin somut türleri), bellek optimizasyonları.
- Hamle seçim oranları, Late Acceptance geçmiş uzunluğu ve diğer varsayılan parametreler (kıyaslamayla ayarlanır).
- CP-SAT modelinin yazım biçimi (adil olması şartıyla: bilinen iyi uygulamalarla).
- Test adları, dosya bölünmesi, örnek veri üretimi.

## 12. Kararlar

Geliştiricinin kararları: planlama çözücüsü yapılacak; ilk problem vardiya çizelgeleme; ücretsiz yayınlanabilir; "nasıl" kısmı bana bırakıldı.

Benim çağrılarım (itiraz edilebilir):
1. Yaklaşım C: üç kural şekli, grup bazlı artımlı puanlama.
2. Çalışma adı Planwright.
3. `net8.0;net10.0`, çalışma zamanı bağımlılığı yok.
4. Puan türü `HardSoftScore`; varsayılan kabul ölçütü Late Acceptance.
5. v0'da genetik katman yok; kanıt sonrası ilk aday.
6. v0 sınırları: tek varlık sınıfı, tek değişken, null yok, tek iş parçacığı.
7. Geç/kal ölçütü §7'deki üç şart; karar kümesi ilk 10 örnek; 5 tohumun medyanı.
8. Kararı belirleyen karşılaştırma CP-SAT tek işçiyle; tüm çekirdekli sonuç yanında raporlanır.
9. Blok hamleleri ve sıralı grup yardımcısı (`orderBy`, `Runs`) v0'a dahil; süre tahmini 4–6 hafta.
10. Satır sayımı kuralı §7'deki gibi.
11. Yeni repo `D:\MerutoDev\planwright` altında açılır; GitHub'a gönderme geliştiricinin sözüyle.
