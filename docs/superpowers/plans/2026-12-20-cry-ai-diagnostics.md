# План: диагностика ИИ плача (гейт attention / DSP-fallback) на Parent

Одобрение: 2026-12-20, владелец: «Да» — спека и план одобрены (после device-прогона: «ИИ плача
не работает — многие звуки пропускает: голоса, шум от аудиокниги и т.д.»).

- [x] 1. Добавить в `DiagnosticsReportBuilder` и его тесты строки для Parent при наличии
  `CryAiDiagnostics`: «ИИ плача: активен|окно не набрано|недоступен (DSP-fallback)|выключен»,
  «Вероятность плача: 0.xx» (InvariantCulture, 2 знака), «Плач подтверждён: да/нет»; для
  Child/без сессии строки не выводятся.
  Факт: `AppendCryAi`/`FormatCryAiState`/`FormatCryAiProbability`; +5 тестов в
  `DiagnosticsReportBuilderTests`.
- [x] 2. В `BabyMonitor.Application` добавить immutable `CryAiDiagnosticsState` (enum Off/
  WarmingUp/Active/Unavailable) и record `CryAiDiagnostics(State, LastProbability?, CryConfirmed)`
  с валидацией (вероятность 0..1 либо null; `CryConfirmed` только при `Active`); добавить
  свойство `CryAiDiagnostics` в `MediaSessionSnapshot`, допустимое только для Parent.
  Факт: `src/BabyMonitor.Application/Media/CryAiDiagnostics.cs`; +11 тестов в
  `CryAiDiagnosticsTests`.
- [x] 3. В `MonitoringMediaCoordinator` снимать состояние локального `CryDetector` (`IsReady`,
  `IsAvailable`, `IsCryConfirmed`, `LastProbability`) в `CryAiDiagnostics` и публиковать в снимке
  при смене состояния/вероятности; при `CryAiEnabled=false` — `Off`; сброс в Start/Reconnecting/
  Finalize. Coordinator-тесты с `FakeCryClassifier` (0.9 → подтверждён; 0.05 → нет;
  AlwaysFail → Unavailable; тумблер выключен → Off; Child → null).
  Факт: `UpdateCryAiDiagnostics`/`DetermineCryAiState` в `MonitoringMediaCoordinator.Publishing.cs`;
  +3 теста в `MonitoringMediaCoordinatorTests`; Application 609, всего 1044/1044.
- [x] 4. В `DiagnosticsActivity` + `strings.xml` + `activity_diagnostics.xml` добавить строку
  TextView «ИИ плача: …» (ru-only, без новых переводов; формат строки через строковый ресурс).
  Факт: `diagnostics_cry_ai_format` и строки состояний; `RenderCryAi`/`MapCryAiState`.
- [x] 5. `dotnet test` (все проекты), `dotnet build -c Release` (0/0),
  `dotnet format --verify-no-changes`, vuln scan, `git diff --check`.
  Факт: build Release 0/0; тесты Domain 48, Architecture 143, Infrastructure 244, Application 609
  — всего 1044/1044; format exit 0; vuln чисто; diff --check чисто.
- [x] 5a. Пересобрать подписанный APK, установить на Parent.
  Факт: `bm-apk3\io.github.dzirt089.babymonitor-Signed.apk` (SHA-256 `be586a23…`) установлен на
  Parent (versionCode 701, versionName 0.7.1).
- [ ] 6. Открыть «Диагностика» на Parent (после разблокировки планшета — экран сейчас на
  блокировке с PIN). Ожидается: при включённом тумблере и тишине «ИИ плача: активен · вероятность:
  0.00 · подтверждён: нет»; выключить тумблер → «выключен»; громкий голос/аудиокнига → смотреть
  вероятность и подтверждение (0.xx, подтверждён: да/нет) — однозначно отличит ложное
  подтверждение от DSP-fallback; если окажется `Unavailable`/`WarmingUp` — отдельная задача:
  разобраться с инференсом на устройстве (лог `Cry model unavailable`, native lib и т.п.).
- [ ] 7. Записать результат в `TASK.md` (прогресс) и при необходимости — в
  `docs/operations/device-test-results-2026-12-20.md`.
  - тумблер ON, тишина: «активен», вероятность 0.00, «подтверждён: нет»;
  - тумблер OFF: «выключен»;
  - громкий голос/аудиокнига при ON: зафиксировать вероятность и подтверждение — отличить
    ложное подтверждение от DSP-fallback;
  - если окажется `Unavailable`/`WarmingUp` — отдельная задача: разобраться с инференсом на
    устройстве (лог `Cry model unavailable`, native lib и т.п.).
- [ ] 7. Записать результат в `TASK.md` (прогресс) и при необходимости — в
  `docs/operations/device-test-results-2026-12-20.md`.
