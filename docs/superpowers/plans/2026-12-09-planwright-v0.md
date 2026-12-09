# Planwright v0 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Vardiya çizelgeleme probleminde OR-Tools CP-SAT ile ölçülerek karşılaştırılabilen, kuralları C# ile yazılan, artımlı puanlamalı bir .NET planlama çözücüsünün kanıt sürümünü (v0) yazmak.

**Architecture:** Kullanıcı tek varlık sınıfı + tek planlama değişkeni + üç şekilli kurallar (tek varlık, anahtar paylaşan çiftler, anahtara göre gruplar) tanımlar. `ScoreDirector` her kural için artımlı durum tutar ve "geri al → ata → ekle" protokolüyle puanı günceller; ayrı bir `ScratchEvaluator` aynı kuralları sıfırdan hesaplayarak onu doğrular. Arama: açgözlü başlangıç kurucu + tohumlu yerel arama (Late Acceptance varsayılan, Tabu, Simulated Annealing).

**Tech Stack:** C#, .NET SDK 11 ile derleme; kütüphane `net8.0;net10.0`; xUnit; benchmarks projesinde `Google.OrTools`. GitHub Actions.

**Spec:** `docs/superpowers/specs/2026-12-09-planning-solver-design.md` — uygulayıcı önce bunu okur; çelişkide spec bağlayıcıdır.

## Global Constraints

- Kök ad alanı ve paket adı `Planwright`. İsim tek yerden değişebilsin: `Directory.Build.props` içinde `<Product>` ve proje adları dışında elle yazılmış "Planwright" metni yalnızca README'de.
- `src/Planwright` hedefleri `net8.0;net10.0`; **çalışma zamanı bağımlılığı yok**. `Google.OrTools` yalnızca `benchmarks/`.
- `Nullable=enable`, `TreatWarningsAsErrors=true`, `LangVersion=latest`, `Deterministic=true`.
- Kütüphane stdout/stderr/log yazmaz, ağa çıkmaz, telemetri yok.
- Public API ve kod içi metinler İngilizce.
- Puan aritmetiği `checked`.
- Stub / `NotImplementedException` yok. Bir şey yapılamıyorsa görev tamamlanmaz, ledger'a yazılır.
- v0 sınırları: tek varlık sınıfı, varlık başına tek değişken, atanmış değişken null olamaz, tek iş parçacığı.
- Kıyaslama veri dosyaları repoya girmez (`benchmarks/data/` git-ignore). İndirme kullanıcı onayıyla yapılır.
- Ölçülmemiş performans iddiası README'ye ya da rapora yazılmaz.
- Commit mesajları şu satırla biter: `Co-Authored-By: Claude Fable 5.2 <noreply@anthropic.com>`
- Push, remote ekleme, NuGet yayını yapılmaz.
- Her görevin son doğrulaması: `dotnet test -c Release` (tüm testler yeşil, 0 uyarı).

## Review Focus

1. **Aynı varlık nesnesi listede iki kez** → `Solver.Create` `ArgumentException` (kimlik indeksle tutulduğu için sessizce yanlış puan üretirdi). Task 2: `Create_DuplicateEntityReference_Throws`.
2. **Anahtar fonksiyonu null döndürür** → kural adını içeren `InvalidOperationException`; sessiz atlama yok. Task 4: `NullKey_ThrowsNamingConstraint`.
3. **Saf olmayan kural fonksiyonu** (dış değişkene bakan) → `WithFullAssert()` altında kural adını içeren `ScoreCorruptionException`. Task 4: `ImpureConstraint_FullAssert_DetectsCorruption`.
4. **Hamle üretilemeyen model** (tek değer ya da kilitsiz tek varlık + tek değer) → sonsuz yeniden örnekleme yok; arama hemen biter, başlangıç çözümü döner. Task 6: `SingleValueRange_TerminatesWithoutSpinning`.
5. **Aynı solver ile ikinci `Solve`** → durum sıfırlanır; aynı tohum ve adım sınırıyla aynı sonuç. Task 6: `SolveTwice_SameSeed_SameResult`.

---

## Dosya yapısı

```
Planwright.slnx
Directory.Build.props
Directory.Packages.props
.github/workflows/ci.yml
README.md
src/Planwright/
  Score/HardSoftScore.cs
  Model/PlanningModel.cs            PlanningModel (static), PlanningModel<TEntity,TValue>
  Model/VariableAccessor.cs         expression → getter/setter
  Constraints/ConstraintBuilder.cs  ConstraintBuilder<TEntity> + üç fluent builder
  Constraints/Group.cs              Group<TEntity,TKey>, Run
  Constraints/ConstraintDefinitions.cs   internal: Each/Pair/Group tanımları
  Constraints/ScratchEvaluator.cs   internal: sıfırdan hesap
  Constraints/ScoreDirector.cs      internal: artımlı motor
  Constraints/EachState.cs / PairState.cs / GroupState.cs
  Constraints/ScoreCorruptionException.cs
  Search/Xoshiro256.cs              internal PRNG
  Search/Move.cs, MoveSelector.cs
  Search/ConstructionHeuristic.cs
  Search/Acceptor.cs                public: Acceptor fabrika + üç iç uygulama
  Search/Solver.cs                  Solver (static), Solver<TEntity,TValue>, SolveResult, SolveStatus
  Explain/ScoreExplanation.cs       ScoreExplanation, ConstraintSummary, ConstraintMatch
tests/Planwright.Tests/             her src klasörü için aynı adlı test klasörü
samples/ShiftRostering/Program.cs
benchmarks/Planwright.Benchmarks/
  Nrp/NrpInstance.cs, NrpParser.cs, NrpVerifier.cs
  Nrp/NrpPlanwrightModel.cs, NrpCpSatModel.cs
  Runner/BenchmarkRunner.cs, ReportWriter.cs, Program.cs
tests/Planwright.Benchmarks.Tests/  parser, verifier, model eşitliği
```

---

### Task 1: Temel ve HardSoftScore

**Files:**
- Create: `Planwright.slnx`, `Directory.Build.props`, `Directory.Packages.props`, `.github/workflows/ci.yml`, `README.md` (başlık + "work in progress")
- Create: `src/Planwright/Planwright.csproj`, `src/Planwright/Score/HardSoftScore.cs`
- Create: `tests/Planwright.Tests/Planwright.Tests.csproj` (`net8.0;net10.0`, xUnit), `tests/Planwright.Tests/Score/HardSoftScoreTests.cs`

**Interfaces:**
- Produces:
```csharp
namespace Planwright;
public readonly record struct HardSoftScore(long Hard, long Soft) : IComparable<HardSoftScore>
{
    public static HardSoftScore Zero { get; }
    public static HardSoftScore OfHard(long hard);
    public static HardSoftScore OfSoft(long soft);
    public static HardSoftScore Of(long hard, long soft);
    public bool IsFeasible { get; }                 // Hard >= 0
    // operators: + - unary- *(HardSoftScore,long)  < > <= >=   (hepsi checked)
    public int CompareTo(HardSoftScore other);      // önce Hard, sonra Soft
    public override string ToString();              // "0hard/-128soft"
}
```

- [ ] **Step 1:** Solution ve projeleri oluştur; `InternalsVisibleTo("Planwright.Tests")` ve `("Planwright.Benchmarks.Tests")` ekle. CI: `ubuntu-latest`, `actions/setup-dotnet` (8.0.x, 10.0.x, 11.0.x), `dotnet build -c Release`, `dotnet test -c Release --no-build`; eylemler sürüm etiketiyle sabitlenir, `permissions: contents: read`.
- [ ] **Step 2: Başarısız testleri yaz**
```csharp
[Fact] void Compare_HardDominatesSoft()        // Of(-1, 1000) < Of(0, -1000)
[Fact] void Compare_SoftBreaksTies()           // Of(0,-5) < Of(0,-4)
[Fact] void Add_Subtract_Negate()              // Of(1,2)+Of(3,4)==Of(4,6); Of(1,2)-Of(3,4)==Of(-2,-2); -Of(1,-2)==Of(-1,2)
[Fact] void Multiply()                         // Of(1,-2)*3==Of(3,-6)
[Fact] void IsFeasible()                       // Of(0,-9).IsFeasible; !Of(-1,0).IsFeasible
[Fact] void ToString_Format()                  // Of(0,-128).ToString()=="0hard/-128soft"
[Fact] void Add_Overflow_Throws()              // Of(long.MaxValue,0)+OfHard(1) → OverflowException
```
- [ ] **Step 3:** `dotnet test -c Release` → derleme hatası (tip yok).
- [ ] **Step 4:** `HardSoftScore`'u yaz.
- [ ] **Step 5:** `dotnet test -c Release` → 7 test × 2 TFM geçer.
- [ ] **Step 6:** Commit: `chore: solution, CI and HardSoftScore`

### Task 2: Model ve değişken erişimi

**Files:**
- Create: `src/Planwright/Model/PlanningModel.cs`, `src/Planwright/Model/VariableAccessor.cs`
- Test: `tests/Planwright.Tests/Model/PlanningModelTests.cs`

**Interfaces:**
- Consumes: `ConstraintBuilder<TEntity>` (Task 3'te gelir; bu görevde `Constraints(...)` yalnızca delegeyi saklar — ConstraintBuilder sınıfını bu görevde boş kabuk olarak **açma**; `Constraints` metodunu Task 3 ekler).
- Produces:
```csharp
public static class PlanningModel
{
    public static PlanningModel<TEntity, TValue> For<TEntity, TValue>(
        Expression<Func<TEntity, TValue>> variable,
        IEnumerable<TEntity> entities,
        IEnumerable<TValue> values)
        where TEntity : class where TValue : notnull;
}
public sealed class PlanningModel<TEntity, TValue> where TEntity : class where TValue : notnull
{
    public PlanningModel<TEntity, TValue> Pin(Func<TEntity, bool> isPinned);
    public PlanningModel<TEntity, TValue> Sequence<TRow, TOrder>(
        Func<TEntity, TRow> row, Func<TEntity, TOrder> order)
        where TRow : notnull where TOrder : IComparable<TOrder>;
    // internal: IReadOnlyList<TEntity> Entities; IReadOnlyList<TValue> Values;
    //           VariableAccessor<TEntity,TValue> Variable; bool[] Pinned (Snapshot'ta hesaplanır)
    //           int[][]? Rows (satır başına, order'a göre sıralı varlık indeksleri), TOrder karşılaştırması için
    //           internal ModelSnapshot<TEntity,TValue> Snapshot();   // doğrular ve dondurur
}
internal sealed class ModelSnapshot<TEntity, TValue> where TEntity : class where TValue : notnull
{
    public IReadOnlyList<TEntity> Entities { get; }
    public IReadOnlyList<TValue> Values { get; }
    public VariableAccessor<TEntity, TValue> Variable { get; }
    public bool[] Pinned { get; }                 // Snapshot anında bir kez hesaplanır
    public int[] PinnedValueIndex { get; }        // kilitli varlık için değer indeksi, değilse -1
    public int[][]? Rows { get; }                 // Sequence verildiyse: satır başına, order'a göre sıralı varlık indeksleri
    public int[]? RowOf { get; }  public int[]? PositionInRow { get; }
    public IReadOnlyList<ConstraintDefinition<TEntity>> Constraints { get; }   // Task 3 ekler
}
internal sealed class VariableAccessor<TEntity, TValue>
{
    public static VariableAccessor<TEntity, TValue> From(Expression<Func<TEntity, TValue>> e);
    public TValue Get(TEntity entity);
    public void Set(TEntity entity, TValue value);
}
```
- `Snapshot()` kuralları: `entities` ve `values` bir kez enumerate edilir; `values` boşsa ve en az bir kilitsiz varlık varsa `ArgumentException`; aynı varlık referansı iki kez → `ArgumentException`; kilitli varlığın mevcut değeri `values` içinde (`EqualityComparer<TValue>.Default`) yoksa `ArgumentException`; kilitsiz varlıkların mevcut değeri yok sayılır. `variable` ifadesi yazılabilir bir property ya da alan erişimi değilse `For` `ArgumentException` atar. `Sequence` içinde aynı satırda aynı `order` değeri iki kez → `ArgumentException`.

- [ ] **Step 1: Başarısız testleri yaz**
```csharp
[Fact] void For_PropertyVariable_GetSetRoundTrip()
[Fact] void For_FieldVariable_GetSetRoundTrip()
[Fact] void For_ReadOnlyProperty_Throws()            // ArgumentException
[Fact] void For_MethodCallExpression_Throws()        // s => s.GetEmployee()
[Fact] void Snapshot_EnumeratesInputsOnce()          // sayaçlı tek kullanımlık enumerable; sayaç == 1
[Fact] void Snapshot_EmptyValuesWithUnpinnedEntity_Throws()
[Fact] void Snapshot_EmptyEntities_IsValid()
[Fact] void Create_DuplicateEntityReference_Throws() // Review Focus 1 (Snapshot üzerinden)
[Fact] void Snapshot_PinnedEntityValueNotInRange_Throws()
[Fact] void Snapshot_Sequence_BuildsRowsOrdered()    // 2 satır × 3 gün karışık sırada → her satır order'a göre sıralı indeksler
[Fact] void Snapshot_Sequence_DuplicateOrderInRow_Throws()
```
- [ ] **Step 2:** Çalıştır → başarısız.
- [ ] **Step 3:** Uygula. Getter/setter `Expression.Lambda(...).Compile()` ile; sıcak yolda reflection yok.
- [ ] **Step 4:** `dotnet test -c Release` → geçer.
- [ ] **Step 5:** Commit: `feat: planning model and variable accessor`

### Task 3: Kural tanımları ve sıfırdan hesaplayıcı

**Files:**
- Create: `src/Planwright/Constraints/ConstraintBuilder.cs`, `Group.cs`, `ConstraintDefinitions.cs`, `ScratchEvaluator.cs`
- Create: `src/Planwright/Explain/ScoreExplanation.cs` (yalnızca `ConstraintMatch` kaydı; geri kalanı Task 7)
- Modify: `src/Planwright/Model/PlanningModel.cs` (`Constraints` metodu)
- Test: `tests/Planwright.Tests/Constraints/ConstraintBuilderTests.cs`, `ScratchEvaluatorTests.cs`, `GroupTests.cs`

**Interfaces:**
- Produces:
```csharp
// PlanningModel<TEntity,TValue>:
public PlanningModel<TEntity, TValue> Constraints(Action<ConstraintBuilder<TEntity>> define);

public sealed class ConstraintBuilder<TEntity> where TEntity : class
{
    public EachConstraint<TEntity> ForEach(string name);
    public PairConstraint<TEntity> ForEachPair<TKey>(string name, Func<TEntity, TKey> key) where TKey : notnull;
    public GroupConstraint<TEntity, TKey> ForEachGroup<TKey>(string name, Func<TEntity, TKey> key) where TKey : notnull;
    public GroupConstraint<TEntity, TKey> ForEachGroup<TKey, TOrder>(string name, Func<TEntity, TKey> key,
        Func<TEntity, TOrder> orderBy) where TKey : notnull where TOrder : IComparable<TOrder>;
}
public sealed class EachConstraint<TEntity>
{
    public EachConstraint<TEntity> Where(Func<TEntity, bool> predicate);       // birden çok Where: AND
    public void Penalize(HardSoftScore weight);  public void Penalize(Func<TEntity, HardSoftScore> weight);
    public void Reward(HardSoftScore weight);    public void Reward(Func<TEntity, HardSoftScore> weight);
}
public sealed class PairConstraint<TEntity>
{
    public PairConstraint<TEntity> Where(Func<TEntity, TEntity, bool> predicate);
    public void Penalize(HardSoftScore weight);  public void Penalize(Func<TEntity, TEntity, HardSoftScore> weight);
    public void Reward(HardSoftScore weight);    public void Reward(Func<TEntity, TEntity, HardSoftScore> weight);
}
public sealed class GroupConstraint<TEntity, TKey>
{
    public GroupConstraint<TEntity, TKey> IncludingKeys(IEnumerable<TKey> keys);
    public void Penalize(Func<Group<TEntity, TKey>, HardSoftScore> weight);
    public void Reward(Func<Group<TEntity, TKey>, HardSoftScore> weight);
}
public sealed class Group<TEntity, TKey>
{
    public TKey Key { get; }
    public int Count { get; }
    public IReadOnlyList<TEntity> Members { get; }      // orderBy varsa ona göre, yoksa varlık indeksine göre
    public IEnumerable<Run> Runs(Func<TEntity, bool> predicate);
}
public readonly record struct Run(int Start, int Length);

public sealed record ConstraintMatch(string ConstraintName, HardSoftScore Score,
    IReadOnlyList<object> Entities, object? GroupKey);

// internal
internal abstract class ConstraintDefinition<TEntity> { public string Name { get; } }
// EachDefinition, PairDefinition<TKey>, GroupDefinition<TKey>: yukarıdaki delegeleri ve işareti (+1 reward / -1 penalize) taşır.
internal static class ScratchEvaluator
{
    // assigned[i] == false olan varlıklar hiçbir kurala girmez.
    public static HardSoftScore Total<TEntity>(IReadOnlyList<ConstraintDefinition<TEntity>> constraints,
        IReadOnlyList<TEntity> entities, bool[] assigned) where TEntity : class;
    public static IReadOnlyDictionary<string, HardSoftScore> PerConstraint<TEntity>(...aynı parametreler...);
    public static IReadOnlyList<ConstraintMatch> Matches<TEntity>(...aynı parametreler...);   // yalnızca sıfırdan farklı katkılar
}
```
- Anlam kuralları (iki motor için de bağlayıcı): `Penalize(w)` katkısı `-w`, `Reward(w)` katkısı `+w`. Sabit ağırlıkta negatif bileşen → tanım anında `ArgumentException`. Çift: aynı anahtarlı, farklı iki varlık; her sırasız çift bir kez; `a` küçük indeksli olan. Grup: anahtar başına atanmış üyeler; `IncludingKeys` anahtarları üyesiz olsa da değerlendirilir; diğer boş gruplar yoktur. Terminal çağrısı (`Penalize`/`Reward`) yapılmamış kural, boş/tekrarlı kural adı ve kuralsız model → `Snapshot()` `InvalidOperationException`. `ScratchEvaluator` bilerek saf ve basittir (çiftler için O(n²) döngü, gruplar için sözlük); optimize edilmez. Bu görevle birlikte kuralsız model geçersiz olduğundan Task 2 testlerindeki modellere tek satırlık bir kural eklenir.

- [ ] **Step 1: Başarısız testleri yaz.** Ortak fixture `TinyRoster`: gün dizisi `[1,1,2,3]` olan 4 vardiya `S0..S3`, çalışanlar `A,B`; atama `S0=A,S1=A,S2=A,S3=B`. Kurallar: `"Not B"` ForEach, `Where(Employee==B)`, 1 hard; `"Same day"` ForEachPair key=Employee, `Where(a.Day==b.Day)`, 1 hard; `"Load squared"` ForEachGroup key=Employee, `IncludingKeys([A,B])`, soft `Count*Count`.
```csharp
[Fact] void Total_TinyRoster()                  // Of(-2, -10)
[Fact] void PerConstraint_TinyRoster()          // "Not B"=Of(-1,0); "Same day"=Of(-1,0); "Load squared"=Of(0,-10)
[Fact] void Matches_TinyRoster()                // 4 eşleşme: S3; (S0,S1); grup A (GroupKey==A, 3 varlık); grup B
[Fact] void Pair_CanonicalOrder()               // Where içinde a'nın indeksi < b'nin indeksi olduğu doğrulanır
[Fact] void IncludingKeys_EmptyGroupEvaluated() // hepsi A'ya atanınca: Penalize(g => OfSoft(g.Count==0 ? 7 : 0)) → B için -7
[Fact] void UnassignedEntities_Excluded()       // assigned[3]=false → Of(-1,-9)
[Fact] void Reward_AddsPositive()
[Fact] void OrderedGroup_MembersSortedByOrderBy()   // varlık listesi ters gün sırasında verilir; Members gün sırasında
[Fact] void Runs_FindsConsecutiveRuns()         // bayraklar [T,T,F,T,F,F,T] → (0,2),(3,1),(6,1)
[Fact] void Runs_Empty_And_AllTrue()            // [] → yok; [T,T,T] → (0,3)
[Fact] void Penalize_NegativeConstant_Throws()
[Fact] void Snapshot_ConstraintWithoutTerminal_Throws()
[Fact] void Snapshot_DuplicateConstraintName_Throws()
[Fact] void Snapshot_NoConstraints_Throws()
```
- [ ] **Step 2:** Çalıştır → başarısız.
- [ ] **Step 3:** Uygula.
- [ ] **Step 4:** `dotnet test -c Release` → geçer.
- [ ] **Step 5:** Commit: `feat: constraint definitions and from-scratch evaluator`

### Task 4: Artımlı puan motoru

**Files:**
- Create: `src/Planwright/Constraints/ScoreDirector.cs`, `EachState.cs`, `PairState.cs`, `GroupState.cs`, `ScoreCorruptionException.cs`
- Test: `tests/Planwright.Tests/Constraints/ScoreDirectorTests.cs`, `ScoreDirectorRandomizedTests.cs`

**Interfaces:**
- Consumes: Task 2 `ModelSnapshot`, Task 3 tanımları ve `ScratchEvaluator`.
- Produces:
```csharp
public sealed class ScoreCorruptionException : Exception   // Message kural adını ve iki puanı içerir
{ public string ConstraintName { get; } }

internal sealed class ScoreDirector<TEntity, TValue> where TEntity : class where TValue : notnull
{
    public ScoreDirector(ModelSnapshot<TEntity, TValue> model);
    public int EntityCount { get; }
    public int ValueCount { get; }
    public HardSoftScore Score { get; }                 // O(1)
    public bool IsAssigned(int entity);
    public int ValueIndexOf(int entity);                // atanmamışsa -1
    public void Assign(int entity, int valueIndex);     // atanmamış → atanmış; varlığın property'sini de yazar
    public void Change(int entity, int valueIndex);     // retract → set → insert
    public void Unassign(int entity);                   // başlangıç kurucunun deneme-geri alması için
    public void LoadAssignment(ReadOnlySpan<int> valueIndexes);   // durumu sıfırla, tümünü ata (-1 = atanmamış)
    public void AssertConsistent();                     // ScratchEvaluator.PerConstraint ile kural kural karşılaştırır
    public IReadOnlyList<ConstraintMatch> Matches();    // ScratchEvaluator.Matches ile aynı küme
}
```
- Protokol (spec §5.1): `Change` önce eski değerle tüm kurallardan katkıyı geri alır, sonra property'yi yazar, sonra ekler. Çift katkıları saklanmak zorunda değildir (geri alırken eski değerle yeniden hesaplanabilir); her varlığın **eklendiği andaki anahtarı** saklanır. Grup: eski ve yeni anahtarın grupları yeniden hesaplanır; `IncludingKeys` dışı grup boşalınca silinir. Kural fonksiyonundan çıkan exception kural adıyla `InvalidOperationException` içine sarılır (inner korunur). Anahtar null → kural adıyla `InvalidOperationException`. Puan toplamında taşma → mesajında kural adı geçen `OverflowException` (spec §5.4). Kilitli varlıklar yapıcıda mevcut değerleriyle atanır.

- [ ] **Step 1: Başarısız testleri yaz**
```csharp
// ScoreDirectorTests (TinyRoster fixture)
[Fact] void LoadAssignment_MatchesScratch()                 // Of(-2,-10)
[Fact] void Change_UpdatesScore()                           // S1: A→B ⇒ Of(-2,-8): "Not B" S1,S3 = -2 hard; "Same day" çifti kalmaz; "Load squared" 4+4
[Fact] void Change_ThenChangeBack_RestoresScoreAndMatches()
[Fact] void Assign_Unassign_RoundTrip()
[Fact] void FixedKeyGroup_RecomputedOnMemberChange()        // key = Day; Penalize(g => OfSoft(g.Members.Count(m => m.Employee==A)))
[Fact] void IncludingKeys_GroupSurvivesEmpty_OtherGroupsRemoved()
[Fact] void PinnedEntities_AssignedAtConstruction()
[Fact] void NullKey_ThrowsNamingConstraint()                // Review Focus 2
[Fact] void ConstraintThrows_WrappedWithConstraintName()
[Fact] void ScoreOverflow_ThrowsOverflowNamingConstraint()  // ağırlık long.MaxValue/2 + 1, iki eşleşme → OverflowException, Message kural adını içerir
[Fact] void ImpureConstraint_FullAssert_DetectsCorruption() // Review Focus 3: ağırlık dış sayaçtan okunur; Change sonrası AssertConsistent → ScoreCorruptionException, ConstraintName doğru
[Fact] void Matches_EqualScratchMatches()                   // küme eşitliği (sıra bağımsız)

// ScoreDirectorRandomizedTests — tohumlar 1..20, her biri:
//   8–40 varlık, 2–6 değer, rastgele gün/beceri alanları; Each + Pair + Group(değişkene bağlı anahtar)
//   + Group(sabit anahtar, orderBy, Runs kullanan) + Group(IncludingKeys) kuralları; bazı varlıklar kilitli.
[Theory] void RandomChanges_IncrementalEqualsScratch(int seed)   // 2.000 rastgele Change; her adımda AssertConsistent
[Theory] void RandomAssignUnassign_IncrementalEqualsScratch(int seed)
[Theory] void MoveAndUndo_RestoresExactScore(int seed)           // 1–5 atamalı bileşik hamle + ters sırada geri alma
```
- [ ] **Step 2:** Çalıştır → başarısız.
- [ ] **Step 3:** Uygula.
- [ ] **Step 4:** `dotnet test -c Release` → geçer. Rastgele testlerde bir tohum başarısız olursa superpowers:systematic-debugging; testi gevşetme.
- [ ] **Step 5:** Commit: `feat: incremental score director with full-assert verification`

### Task 5: PRNG, hamleler, başlangıç kurucu

**Files:**
- Create: `src/Planwright/Search/Xoshiro256.cs`, `Move.cs`, `MoveSelector.cs`, `ConstructionHeuristic.cs`
- Test: `tests/Planwright.Tests/Search/Xoshiro256Tests.cs`, `MoveSelectorTests.cs`, `ConstructionHeuristicTests.cs`

**Interfaces:**
- Produces:
```csharp
internal sealed class Xoshiro256            // xoshiro256**, durum SplitMix64(seed) ile doldurulur
{
    public Xoshiro256(ulong seed);
    public ulong NextULong();
    public int NextInt(int exclusiveMax);   // yansız (rejection); exclusiveMax > 0
    public double NextDouble();             // [0,1): (NextULong() >> 11) * 2^-53
}
internal readonly struct Assignment { public int Entity { get; } public int ValueIndex { get; } }
internal sealed class Move                  // yeniden kullanılan tampon; 1..N atama
{
    public int Count { get; }  public Assignment this[int i] { get; }
    public void Apply<TEntity,TValue>(ScoreDirector<TEntity,TValue> d);   // sırayla Change; eski değerleri saklar
    public void Undo<TEntity,TValue>(ScoreDirector<TEntity,TValue> d);    // ters sırada
}
internal sealed class MoveSelector<TEntity, TValue>
{
    public MoveSelector(ModelSnapshot<TEntity,TValue> model, ScoreDirector<TEntity,TValue> director);
    public bool HasAnyMove { get; }                    // en az bir kilitsiz varlık VE (ValueCount >= 2)
    public bool TryNext(Xoshiro256 rng, Move move);    // false: sınırlı denemede (32) etkili hamle bulunamadı
}
internal static class ConstructionHeuristic
{
    // Kilitsiz varlıklar indeks sırasıyla; her biri için tüm değerler denenir, en iyi puanlı seçilir,
    // eşitlikte en küçük değer indeksi. RNG kullanmaz.
    public static void Run<TEntity,TValue>(ScoreDirector<TEntity,TValue> director, bool[] pinned, CancellationToken ct);
}
```
- Hamle türleri: `Change` (kilitsiz bir varlık, mevcut değerden farklı değer), `Swap` (değerleri farklı iki kilitsiz varlık), model `Sequence` bildirdiyse `BlockSwap` (iki farklı satır, aynı ardışık `order` aralığı; aralıkta iki satırda da bulunan ve kilitsiz olan konumlar değiştirilir; uzunluk 2..7) ve `BlockChange` (bir satır, ardışık aralık 2..7, tek değer). Hiçbir atamayı değiştirmeyen hamle "etkisiz"dir ve yeniden örneklenir. Başlangıç oranları: Sequence yoksa Change %50 / Swap %50; varsa %35 / %35 / BlockSwap %20 / BlockChange %10 (Task 12'de ayarlanabilir, spec §11).

- [ ] **Step 1: Başarısız testleri yaz**
```csharp
[Fact] void SplitMix64_Seed0_ReferenceVector()
    // iç SplitMix64(0) ilk dört çıktı: 0xE220A8397B1DCDAF, 0x6E789E6AA1B965F4, 0x06C45D188009454F, 0xF88BB8A8724C81EC
[Fact] void Xoshiro_Seed0_FirstOutput()
    // new Xoshiro256(0) ilk üç çıktı: 0x99EC5F36CB75F2B4, 0xBF6E1F784956452A, 0x1A5F849D4933E6E0
    // (Bu değerler plan yazılırken referans algoritmanın bağımsız bir uygulamasıyla hesaplandı.)
[Fact] void NextInt_InRange_And_Deterministic()   // 10.000 çekiliş [0,7) içinde; aynı tohum aynı dizi
[Fact] void NextDouble_InUnitInterval()
[Fact] void Selector_NeverTouchesPinned()         // 5.000 hamle
[Fact] void Selector_MovesAreEffective()          // Apply sonrası en az bir varlığın değeri değişmiş
[Fact] void Selector_BlockMoves_OnlyWithSequence()
[Fact] void Selector_BlockSwap_SameOrderRangeAcrossTwoRows()
[Fact] void Selector_NoMovePossible_HasAnyMoveFalse()   // tek değer
[Fact] void Construction_AssignsAllUnpinned_Greedy()    // TinyRoster: sonuç atama ve puan elle hesaplanan değere eşit; test içinde açgözlü adımlar ScratchEvaluator ile yeniden üretilir
[Fact] void Construction_Deterministic()
[Fact] void Construction_HonorsCancellation()
```
- [ ] **Step 2:** Çalıştır → başarısız.
- [ ] **Step 3:** Uygula.
- [ ] **Step 4:** `dotnet test -c Release` → geçer.
- [ ] **Step 5:** Commit: `feat: seeded PRNG, moves and construction heuristic`

### Task 6: Solver, Late Acceptance, sonlandırma

**Files:**
- Create: `src/Planwright/Search/Solver.cs`, `Acceptor.cs`
- Modify: `src/Planwright/Explain/ScoreExplanation.cs` (bu görevde `SolveResult.Explanation` henüz yok; Task 7 ekler)
- Test: `tests/Planwright.Tests/Search/SolverTests.cs`

**Interfaces:**
- Produces:
```csharp
public static class Solver
{
    public static Solver<TEntity, TValue> Create<TEntity, TValue>(PlanningModel<TEntity, TValue> model)
        where TEntity : class where TValue : notnull;       // Snapshot() burada alınır
}
public sealed class Solver<TEntity, TValue>
{
    public Solver<TEntity, TValue> WithSeed(ulong seed);                    // varsayılan 0
    public Solver<TEntity, TValue> WithAcceptor(Acceptor acceptor);         // varsayılan LateAcceptance()
    public Solver<TEntity, TValue> WithFullAssert();
    public Solver<TEntity, TValue> TerminateAfter(TimeSpan limit);
    public Solver<TEntity, TValue> TerminateAfterSteps(long steps);
    public Solver<TEntity, TValue> TerminateAfterUnimprovedSteps(long steps);
    public Solver<TEntity, TValue> TerminateWhenScoreReaches(HardSoftScore target);   // best >= target
    public Solver<TEntity, TValue> OnBestSolutionChanged(Action<HardSoftScore, TimeSpan> callback);
    public SolveResult Solve(CancellationToken cancellationToken = default);
}
public sealed class SolveResult
{
    public HardSoftScore Score { get; }
    public SolveStatus Status { get; }
    public long Steps { get; }
    public TimeSpan Elapsed { get; }
}
public enum SolveStatus { Completed, Cancelled }
public abstract class Acceptor
{
    public static Acceptor LateAcceptance(int historySize = 400);
    // Tabu ve SimulatedAnnealing Task 7'de eklenir.
    // internal: Reset(HardSoftScore initial, Xoshiro256 rng); bool Accept(current, candidate, Move); OnStep(...)
}
```
- Kurallar: bir "adım" = bir hamlenin değerlendirilmesi (kabul ya da ret). Late Acceptance: aday puan ≥ `historySize` adım önceki puan ya da ≥ mevcut puan ise kabul. En iyi çözüm yalnızca **kesin** iyileşmede güncellenir ve `int[]` değer indeksleri olarak saklanır. Dönüşte en iyi atama varlıklara yazılır. Sonlandırma hiç verilmemişse `Solve` `InvalidOperationException`. Süre her adımda değil, her 256 adımda bir kontrol edilir (`Stopwatch`). `WithFullAssert` her Apply ve Undo sonrası `AssertConsistent` çağırır. `Solve` her çağrıda director'ı, RNG'yi ve acceptor'ı sıfırdan kurar. Kural fonksiyonu exception atarsa varlıklar en iyi çözüme döndürülür, exception yeniden fırlatılır. İptalde en iyi çözüm döner, `Status = Cancelled`.

- [ ] **Step 1: Başarısız testleri yaz**
```csharp
[Fact] void Solve_NoTermination_Throws()
[Fact] void Solve_EmptyEntities_ReturnsZeroScore()
[Fact] void Solve_AllPinned_ReturnsCurrentScore_NoSteps()
[Fact] void Solve_ImprovesOverConstruction_OnTinyRoster()
[Fact] void Solve_FindsBruteForceOptimum()
    // 6 vardiya (günler [1,1,2,2,3,3]), 3 çalışan, TinyRoster kuralları + beceri kuralı;
    // 3^6=729 atama ScratchEvaluator ile taranır → optimum; Solve(seed 1, TerminateAfterSteps(20_000)).Score == optimum
[Fact] void Solve_SameSeedAndStepLimit_IdenticalAssignments()     // iki ayrı model kopyası, seed 7, 5.000 adım
[Fact] void SolveTwice_SameSeed_SameResult()                       // Review Focus 5
[Fact] void SingleValueRange_TerminatesWithoutSpinning()           // Review Focus 4: TerminateAfter(10 dk) verilse de < 1 sn'de döner, Steps == 0
[Fact] void TerminateAfterSteps_ExactStepCount()
[Fact] void TerminateAfterUnimprovedSteps_Stops()
[Fact] void TerminateWhenScoreReaches_StopsEarly()
[Fact] void TerminateAfter_TimeLimit_Respected()                   // 200 ms sınır → Elapsed < 2 sn
[Fact] void Cancellation_ReturnsBestSoFar_StatusCancelled()
[Fact] void EntitiesHoldBestSolutionOnReturn()                     // ScratchEvaluator.Total(varlıklar) == result.Score
[Fact] void OnBestSolutionChanged_ScoresStrictlyIncrease()
[Fact] void FullAssert_PassesOnPureModel()                         // 2.000 adım, exception yok
[Fact] void ConstraintThrowsMidSearch_EntitiesRestoredToBest()
[Fact] void BlockMoves_EscapeMinRunBarrier()
    // 2 çalışan × 8 gün hücre modeli, kesin kural: her çalışanda çalışma dizileri en az 2 gün (Runs ile);
    // esnek kural yalnızca blok kaydırmayla iyileşebilecek biçimde kurulur.
    // Sequence ile: optimuma (kaba kuvvet 2^16) ulaşır; aynı model Sequence'siz aynı adım sınırında ulaşamaz.
```
- [ ] **Step 2:** Çalıştır → başarısız.
- [ ] **Step 3:** Uygula.
- [ ] **Step 4:** `dotnet test -c Release` → geçer. `BlockMoves_EscapeMinRunBarrier` Sequence'siz kolda da optimuma ulaşıyorsa test modeli yanlıştır: modeli düzelt (hamleyi zayıflatma), ruling yaz.
- [ ] **Step 5:** Commit: `feat: solver with late acceptance, terminations and determinism`

### Task 7: Gerekçe, Tabu ve Simulated Annealing

**Files:**
- Modify: `src/Planwright/Explain/ScoreExplanation.cs`, `src/Planwright/Search/Acceptor.cs`, `src/Planwright/Search/Solver.cs`
- Test: `tests/Planwright.Tests/Explain/ScoreExplanationTests.cs`, `tests/Planwright.Tests/Search/AcceptorTests.cs`

**Interfaces:**
- Produces:
```csharp
public sealed class ScoreExplanation
{
    public HardSoftScore Score { get; }
    public IReadOnlyList<ConstraintSummary> Constraints { get; }   // tanım sırasıyla, sıfır katkılılar dahil
    public IReadOnlyList<ConstraintMatch> Matches { get; }         // yalnızca sıfırdan farklı katkılar
    public HardSoftScore ScoreOf(object entity);                   // varlığın yer aldığı eşleşmelerin toplamı; bilinmeyen nesne → Zero
}
public sealed record ConstraintSummary(string Name, HardSoftScore Score, int MatchCount);
// SolveResult:
public ScoreExplanation Explanation { get; }       // en iyi çözüm geri yüklendikten sonra kurulur
// Acceptor:
public static Acceptor Tabu(int tenure = 7, int candidates = 64);
public static Acceptor SimulatedAnnealing(double startTemperature = 100.0, double coolingRate = 0.99999, long hardWeight = 1000);
```
- Tabu: her adımda `candidates` hamle örneklenir, tabu olmayanların en iyisi (kötüleştirse de) uygulanır; hamlenin dokunduğu varlıklar `tenure` adım tabu olur; yeni en iyi çözüm üreten tabu hamlesi kabul edilir (aspiration). Burada bir "adım" = bir uygulanan hamle. SA: `delta = hardDelta*hardWeight + softDelta`; `delta >= 0` ise kabul, değilse `rng.NextDouble() < exp(delta / T)`; her adımda `T *= coolingRate`. Parametre doğrulaması: `historySize, tenure, candidates >= 1`, `startTemperature > 0`, `0 < coolingRate < 1`, `hardWeight >= 1` → aksi `ArgumentOutOfRangeException`.

- [ ] **Step 1: Başarısız testleri yaz**
```csharp
[Fact] void Explanation_SumOfConstraintsEqualsScore()
[Fact] void Explanation_TinyRoster_Summaries()          // Task 3 değerleri; MatchCount 1,1,2
[Fact] void Explanation_ScoreOf_Entity()                // TinyRoster'da S3: Of(-1,0) + B grubunun katkısı Of(0,-1) = Of(-1,-1)
[Fact] void Explanation_ScoreOf_UnknownObject_Zero()
[Fact] void Explanation_ReflectsBestSolution_NotLastStep()
[Theory] [InlineData("tabu")] [InlineData("sa")] [InlineData("la")]
void Acceptor_FindsBruteForceOptimum(string kind)       // Task 6'daki 6×3 model, 50.000 adım sınırı
[Theory] ...aynı üç tür...
void Acceptor_Deterministic(string kind)
[Fact] void Acceptor_InvalidParameters_Throw()
[Fact] void Tabu_AllCandidatesTabu_StillProgressesOrStops()   // 2 varlık, tenure 100 → sonsuz döngü yok
```
- [ ] **Step 2–4:** Başarısız gör → uygula → `dotnet test -c Release` geçer.
- [ ] **Step 5:** Commit: `feat: score explanation, tabu and simulated annealing acceptors`

### Task 8: Örnek ve README

**Files:**
- Create: `samples/ShiftRostering/ShiftRostering.csproj` (`net10.0`), `samples/ShiftRostering/Program.cs`
- Modify: `README.md`
- Test: `tests/Planwright.Tests/Samples/ReadmeSampleTests.cs`

- [ ] **Step 1:** Başarısız test: `ReadmeModel_CompilesAndSolvesFeasibly` — spec §4'teki model (14 gün × günde 3 vardiya, 8 çalışan, sabit tohumla üretilmiş beceriler) `TerminateAfterSteps(50_000)`, seed 42 → `result.Score.IsFeasible`.
- [ ] **Step 2:** `Program.cs`: aynı modeli kurar, çözer, puanı, çalışan başına vardiya sayısını ve çiğnenen kuralları yazdırır (stdout'a yazan örnek programdır, kütüphane değil).
- [ ] **Step 3:** README: ne olduğu (3 cümle), spec §4 kod örneği (testteki modelle aynı), v0 sınırları, "benchmarks: see docs/benchmarks.md (pending)". Performans iddiası yok. Lisans satırı: "License: to be added before the first public release."
- [ ] **Step 4:** `dotnet test -c Release` geçer; `dotnet run -c Release --project samples/ShiftRostering` çıkış kodu 0 ve "0hard" içeren puan satırı.
- [ ] **Step 5:** Commit: `docs: shift rostering sample and README`

### Task 9: Kıyaslama verisi — okuyucu ve doğrulayıcı

**Files:**
- Create: `benchmarks/Planwright.Benchmarks/Planwright.Benchmarks.csproj` (`net10.0`, Exe, `Google.OrTools` başvurusu), `Nrp/NrpInstance.cs`, `Nrp/NrpParser.cs`, `Nrp/NrpVerifier.cs`
- Create: `tests/Planwright.Benchmarks.Tests/Planwright.Benchmarks.Tests.csproj` (`net10.0`), `NrpParserTests.cs`, `NrpVerifierTests.cs`, `TestData.cs` (elde yazılmış mini örnek, **sitedeki dosyalardan kopya değil**)

**Interfaces:**
- Produces:
```csharp
public sealed record NrpShiftType(string Id, int Minutes, IReadOnlySet<string> CannotBeFollowedBy);
public sealed record NrpEmployee(string Id, IReadOnlyDictionary<string,int> MaxShifts, int MaxTotalMinutes, int MinTotalMinutes,
    int MaxConsecutiveShifts, int MinConsecutiveShifts, int MinConsecutiveDaysOff, int MaxWeekends, IReadOnlySet<int> DaysOff);
public sealed record NrpShiftRequest(string EmployeeId, int Day, string ShiftId, int Weight);
public sealed record NrpCover(int Day, string ShiftId, int Requirement, int WeightUnder, int WeightOver);
public sealed record NrpInstance(int HorizonDays, IReadOnlyList<NrpShiftType> Shifts, IReadOnlyList<NrpEmployee> Employees,
    IReadOnlyList<NrpShiftRequest> OnRequests, IReadOnlyList<NrpShiftRequest> OffRequests, IReadOnlyList<NrpCover> Cover);
public static class NrpParser { public static NrpInstance Parse(TextReader reader); }
public sealed record NrpEvaluation(int HardViolations, long SoftPenalty, IReadOnlyList<string> Violations) { bool IsFeasible => HardViolations == 0; }
public static class NrpVerifier
{
    // roster[e][d] = vardiya indeksi, izin için -1
    public static NrpEvaluation Evaluate(NrpInstance instance, int[][] roster);
}
```
- Biçim (spec §7, site kılavuzu): `#` yorum; bölümler `SECTION_HORIZON`, `SECTION_SHIFTS` (`Id,dakika,izlenemeyenler|ile ayrılmış`), `SECTION_STAFF` (`Id,MaxShifts(D=14|E=10 biçimi),MaxTotalMinutes,MinTotalMinutes,MaxConsecutiveShifts,MinConsecutiveShifts,MinConsecutiveDaysOff,MaxWeekends`), `SECTION_DAYS_OFF` (`Id,gün,gün,...`), `SECTION_SHIFT_ON_REQUESTS` / `SECTION_SHIFT_OFF_REQUESTS` (`Id,gün,vardiya,ağırlık`), `SECTION_COVER` (`gün,vardiya,ihtiyaç,eksikAğırlık,fazlaAğırlık`). Gün indeksi sıfırdan başlar; gün 0 pazartesidir. Alan sırası gerçek dosyanın yorum başlıklarıyla Step 5'te doğrulanır.
- `NrpVerifier` çözücülerden bağımsız üçüncü uygulamadır; spec §7'deki on kesin kuralı ve üç esnek kuralı, dönem sınırı varsayımlarıyla birebir uygular. Her kesin ihlal `Violations`'a okunur bir satır ekler.

- [ ] **Step 1: Başarısız testleri yaz** — mini örnek: 7 gün, 2 vardiya türü (`E` 480 dk; `L` 480 dk, ardından `E` gelemez), 3 çalışan.
```csharp
[Fact] void Parse_MiniInstance_AllSections()
[Fact] void Parse_IgnoresCommentsAndBlankLines()
[Fact] void Parse_UnknownSection_Throws()            // FormatException, satır numarasıyla
[Fact] void Verify_FeasibleRoster_ZeroViolations_KnownPenalty()   // elle hesaplanmış SoftPenalty
[Fact] void Verify_ForbiddenSuccession()             // L ardından E → 1 ihlal
[Fact] void Verify_MaxConsecutive()  [Fact] void Verify_MinConsecutive_InteriorOnly()   // dönem başı/sonuna değen kısa dizi ihlal değil
[Fact] void Verify_MinConsecutiveDaysOff_InteriorOnly()
[Fact] void Verify_MaxWeekends_SaturdayOrSunday()
[Fact] void Verify_TotalMinutes_MinAndMax()  [Fact] void Verify_MaxShiftsPerType()  [Fact] void Verify_DaysOff()
[Fact] void Verify_Requests_OnAndOff()  [Fact] void Verify_Cover_UnderAndOver()
```
- [ ] **Step 2–4:** Başarısız gör → uygula → `dotnet test -c Release` geçer.
- [ ] **Step 5 (kullanıcı onayı gerekir):** Kullanıcıdan `http://www.schedulingbenchmarks.org/nrp/data/instances1_24.zip` dosyasının `benchmarks/data/` altına indirilmesi için onay iste (dosya adı, kaynak ve boyut belirtilerek) ya da kullanıcının kendisinin indirmesini iste. Sonra `Instance1.txt … Instance10.txt` dosyalarını `NrpParser` ile oku; Instance1 için 14 gün, 8 çalışan, 1 vardiya türü; Instance10 için 28 gün, 40 çalışan, 5 vardiya türü çıkmalı. Uyuşmazlık varsa okuyucuyu gerçek dosya başlıklarına göre düzelt ve testi güncelle.
- [ ] **Step 6:** Commit: `feat(bench): NRP instance parser and independent verifier`

### Task 10: Planwright NRP modeli

**Files:**
- Create: `benchmarks/Planwright.Benchmarks/Nrp/NrpPlanwrightModel.cs`
- Test: `tests/Planwright.Benchmarks.Tests/NrpPlanwrightModelTests.cs`

**Interfaces:**
- Consumes: Task 9 türleri; Planwright public API.
- Produces:
```csharp
public sealed class NrpCell { public int Employee { get; } public int Day { get; } public NrpShiftValue Shift { get; set; } /* + değişmez istek verileri */ }
public sealed class NrpShiftValue { public int Index { get; } /* -1 = Off */ public bool IsWork { get; } }
public static class NrpPlanwrightModel
{
    public static (PlanningModel<NrpCell, NrpShiftValue> Model, IReadOnlyList<NrpCell> Cells) Build(NrpInstance instance);
    public static int[][] ToRoster(NrpInstance instance, IReadOnlyList<NrpCell> cells);
}
```
- Modelleme (spec §7): varlık = (çalışan, gün) hücresi; değerler = vardiya türleri + `Off`. Sabit izin günleri `Off` atanıp `Pin` edilir. `Sequence(row: Employee, order: Day)`. Her site kuralı **ayrı adlı** bir kuraldır. Kesin kurallar ihlal miktarıyla orantılı hard puan verir (ör. en çok ardışık vardiya: aşan gün sayısı; toplam dakika: aşan/eksik dakika / 60 yukarı yuvarlanmış). Kadro: `ForEachGroup(key: (Day, Shift.Index))` + `IncludingKeys(tüm cover anahtarları)`; `Off` anahtarlı gruplar sıfır döner. Esnek puanlar site ağırlıklarıyla birebir; böylece `-Score.Soft == NrpVerifier.SoftPenalty`.

- [ ] **Step 1: Başarısız testleri yaz**
```csharp
[Theory] /* tohumlar 1..30 */ void RandomRoster_SoftEqualsVerifier(int seed)
    // mini örnek ve (varsa benchmarks/data) Instance1–3 üzerinde rastgele atama → ScratchEvaluator soft == -verifier.SoftPenalty
[Theory] void RandomRoster_FeasibilityAgreesWithVerifier(int seed)     // (Score.Hard == 0) == verifier.IsFeasible
[Fact] void Solve_MiniInstance_FeasibleAndVerified()                    // 50.000 adım; verifier.IsFeasible; puanlar eşit
[Fact] void Solve_MiniInstance_FullAssert_NoCorruption()                // 5.000 adım WithFullAssert
[Fact] void DaysOff_ArePinnedToOff()
```
Veri dosyası gerektiren satırlar dosya yoksa atlanır (`Skip`), sessizce geçmez.
- [ ] **Step 2–4:** Başarısız gör → uygula → `dotnet test -c Release` geçer.
- [ ] **Step 5:** Commit: `feat(bench): NRP model on Planwright`

### Task 11: CP-SAT NRP modeli

**Files:**
- Create: `benchmarks/Planwright.Benchmarks/Nrp/NrpCpSatModel.cs`
- Test: `tests/Planwright.Benchmarks.Tests/NrpCpSatModelTests.cs`

**Interfaces:**
- Produces:
```csharp
public sealed record CpSatRun(bool Feasible, bool ProvenOptimal, long Objective, int[][]? Roster,
    IReadOnlyList<(TimeSpan At, long Objective)> Trajectory);
public static class NrpCpSatModel
{
    public static CpSatRun Solve(NrpInstance instance, TimeSpan limit, int workers, int seed);
}
```
- Adil model şartı (spec §11): bilinen iyi uygulamalar — her (çalışan, gün, vardiya) için boolean; ardışıklık kuralları kayan pencere/desen kısıtlarıyla; kadro sapması için tamsayı slack; amaç = site ağırlıklarıyla toplam ceza. `Trajectory` çözüm geri çağrısıyla doldurulur.

- [ ] **Step 1: Başarısız testleri yaz**
```csharp
[Fact] void MiniInstance_OptimalAndVerified()          // ProvenOptimal; verifier.IsFeasible; verifier.SoftPenalty == Objective
[Fact] void MiniInstance_OptimumNotWorseThanPlanwright()   // CP-SAT optimumu <= Planwright'ın 50.000 adımda bulduğu ceza
[Fact] void Instance1_Reaches607()                     // veri varsa: workers 8, 60 sn → Objective == 607 ve verifier doğrular; yoksa Skip
```
`Instance1_Reaches607` okuyucu + doğrulayıcı + CP-SAT modelinin birlikte doğru olduğunun dış kanıtıdır (607 sitede yayınlı en iyi değer). Tutmazsa görev tamamlanmaz: hata okuyucuda, doğrulayıcıda ya da modelde aranır.
- [ ] **Step 2–4:** Başarısız gör → uygula → `dotnet test -c Release` geçer.
- [ ] **Step 5:** Commit: `feat(bench): NRP model on OR-Tools CP-SAT`

### Task 12: Koşucu, rapor ve geç/kal değerlendirmesi

**Files:**
- Create: `benchmarks/Planwright.Benchmarks/Runner/BenchmarkRunner.cs`, `ReportWriter.cs`, `Program.cs`
- Create: `docs/benchmarks.md` (koşudan üretilir)
- Test: `tests/Planwright.Benchmarks.Tests/ReportWriterTests.cs`, `GoNoGoTests.cs`

**Interfaces:**
- Produces:
```csharp
public sealed record RunRecord(int Instance, string Solver /* "planwright" | "cpsat-1" | "cpsat-all" */, int Seed,
    bool FeasibleAt300, long? PenaltyAt10, long? PenaltyAt60, long? PenaltyAt300, TimeSpan? TimeToFeasible);
public sealed record GoNoGo(bool Criterion1, bool Criterion2, bool Criterion3, IReadOnlyList<string> Notes) { bool Go => Criterion1 && Criterion2 && Criterion3; }
public static class GoNoGoEvaluator
{
    public static GoNoGo Evaluate(IReadOnlyList<RunRecord> records, IReadOnlyDictionary<int,long> bestKnown,
        int planwrightModelLines, int cpSatModelLines);
}
```
- Komut: `dotnet run -c Release --project benchmarks/Planwright.Benchmarks -- --data benchmarks/data --instances 1-10 --seeds 5 --limit 300 --out docs/benchmarks.md`
- Her koşu 300 sn sürer; 10 ve 60 sn değerleri izden (en iyi çözüm geri çağrıları) okunur. Planwright: 5 tohum, Late Acceptance, `TerminateWhenScoreReaches(Of(0, -bestKnown))` ile erken durabilir (raporda belirtilir). CP-SAT: tek işçi 5 tohum + tüm çekirdek 1 koşu; optimallik kanıtlanınca durur. Koşular sırayla, makinede başka yük yokken yapılır. Her sonuç `NrpVerifier` ile doğrulanır; doğrulanmayan sonuç "uygunsuz" sayılır.
- Ölçüt hesabı (spec §7, birebir): uzaklık% = `(ceza − bestKnown) / bestKnown × 100`; örnek başına 5 tohumun medyanı; uygunsuz tohum = +∞. Ölçüt 1: her örnekte `planwright` 5/5 `FeasibleAt300`. Ölçüt 2: en az 8 örnekte `medyan(planwright@60) − medyan(cpsat-1@60) ≤ 10`; Planwright medyanı uygunsuzsa (+∞) o örnek geçemez, Planwright uygun ve CP-SAT uygunsuzsa geçer. Ölçüt 3: `planwrightModelLines × 2 ≤ cpSatModelLines`. Satır sayımı: `NrpPlanwrightModel.cs` ve `NrpCpSatModel.cs` içinde boş, yorum ve `using` satırları hariç.
- Rapor: makine (CPU, çekirdek, RAM, OS, .NET sürümü), tarih, commit; örnek başına tablo (üç çözücü, üç süre, medyan uzaklık, uygunluk); satır sayıları; üç ölçütün sonucu; eklenen hamleler ve ayarlanan parametreler; bilinen sınırlamalar. Sonuç olumsuzsa da aynı biçimde yazılır.

- [ ] **Step 1: Başarısız testleri yaz**
```csharp
[Fact] void GoNoGo_AllPass()            [Fact] void GoNoGo_OneSeedInfeasible_FailsCriterion1()
[Fact] void GoNoGo_ThreeInstancesBehind_FailsCriterion2()   // 7/10 → false; 8/10 → true
[Fact] void GoNoGo_MedianUsesInfinityForInfeasibleSeed()
[Fact] void GoNoGo_LineRatio()          // 100 vs 200 → true; 101 vs 200 → false
[Fact] void LineCounter_IgnoresBlankCommentUsing()
[Fact] void Report_ContainsMachineInfoAndAllThreeSolvers()
```
- [ ] **Step 2–4:** Başarısız gör → uygula → `dotnet test -c Release` geçer.
- [ ] **Step 5: Duman koşusu:** `--instances 1 --seeds 1 --limit 20` → rapor üretilir, Instance1'de üç çözücü de uygun.
- [ ] **Step 6: Ayar turu (en fazla bir tur):** Instance 1–10'da 60 sn'lik tek tohumlu koşu. Uygun çözüme ulaşılamayan örnek varsa: hamle oranları, Late Acceptance geçmişi ya da yeni bileşik hamle (spec §5.2 izin verir) ile düzelt; her değişiklik testle gelir ve rapora yazılır. Ölçütler bu turda değiştirilmez.
- [ ] **Step 7: Tam koşu (uzun: en fazla ~9,5 saat, arka planda; kullanıcıya önceden haber verilir):** yukarıdaki komut. Bittiğinde `docs/benchmarks.md` ve `GoNoGo` sonucu.
- [ ] **Step 8:** README'deki "pending" satırını rapor bağlantısı ve **ölçülmüş** tek cümlelik özetle değiştir (iyi ya da kötü).
- [ ] **Step 9:** Commit: `feat(bench): runner, report and go/no-go evaluation`

---

## Bu planın dışında (spec §9)

Genetik/memetik katman, çoklu varlık/değişken, liste değişkenleri, tam kural akışları, lisans dosyası, NuGet yayını, GitHub'a gönderme. Geç/kal sonucundan sonra geliştiriciyle kararlaştırılır.
