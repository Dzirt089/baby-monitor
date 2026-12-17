# План «Семейный продукт» (2026-12-16)

**Спека:** `docs/superpowers/specs/2026-12-16-family-product-design.md`
**Аудит-источник:** `D:\Harness\Work-1\store-readiness-audit-2026-12-16.md` (разделы 1–2; раздел 3 —
следующий Store-этап).
**Ветка/дерево:** `feature/gold-standard` (worktree `baby-monitor-gold-standard`), HEAD старта
`89ced9d`.
**Одобрение:** `Одобрение плана:` заполнено в активном `TASK.md` (сообщение владельца от 2026-12-16).

## Шаг 0. Оформление и фиксация

- Создать эту спеку, план и новый активный `TASK.md` со ссылками и `Одобрение плана:`.
- Зафиксировать в `DECISIONS.md` границы «Семейного продукта», отложенные решения и Store-этап.

## Шаг 1. Тесты и инженерные исправления (Platform.Android/Application/Infrastructure)

Файлы-цели:
- `src/BabyMonitor.Platform.Android/Discovery/NsdPeerDiscovery.cs`, `NsdPeerAdvertiser.cs`
- `src/BabyMonitor.Platform.Android/Qr/QrCameraScanner.cs`
- `src/BabyMonitor.Platform.Android/Audio/AndroidAudioCaptureSession.cs`,
  `AndroidAudioPlaybackSession.cs`
- `src/BabyMonitor.Platform.Android/Connectivity/AndroidConnectivityMonitor.cs`
- `src/BabyMonitor.Platform.Android/ForegroundServices/AndroidForegroundSessionHost.cs`
- `src/BabyMonitor.Platform.Android/Updates/AndroidApkUpdateInstaller.cs`
- `src/BabyMonitor.Application/Media/MonitoringMediaSession.cs`
- `src/BabyMonitor.App/Composition/MediaSessionFactory.cs`, `Presentation/UpdateViewModel.cs`
- соответствующие тесты/фейки/guard-тесты.

Работы:
1. Сначала тесты/проверки на новое поведение (там, где есть тестируемый слой; для Android-классов
   выделить чистые helper-ы или зафиксировать platform-only).
2. NSD Stop/Dispose: учитывать cancellationToken, bounded ожидание; executor на API 34+
   переиспользовать и освобождать.
3. QR: throttle декодирования ~10 Гц без утечки Image/буферов.
4. Capture read==0: пауза + ограничение нулевых чтений с typed fault.
5. Playback written==0: адаптивный backoff 5→20–50 мс.
6. Connectivity: откат частично зарегистрированных callback-ов.
7. Host: guard `_disposed` для BindService/операций.
8. MonitoringMediaSession: optional cleanup observer для codec/dependency.
9. Installer: удалять APK на всех путях ошибки/отмены.
10. Строки MediaSessionFactory/UpdateViewModel — в `strings.xml`/ресурсы.

## Шаг 2. UI/UX, доступность и семейные функции (App + Application/Platform)

Файлы-цели:
- `src/BabyMonitor.Application/Abstractions/Monitoring/IForegroundSessionHost.cs`,
  `src/BabyMonitor.Application/Monitoring/MonitoringScreenModel.cs`
- `src/BabyMonitor.App/MonitoringActivity.cs`, `PairingActivity.cs`, `DiagnosticsActivity.cs`,
  `UpdateActivity.cs`, `MainActivity.cs`
- `src/BabyMonitor.Platform.Android/ForegroundServices/AndroidForegroundSessionHost.cs`
- layout-ы `activity_monitoring.xml`, `activity_pairing.xml`, `activity_update.xml`,
  `activity_diagnostics.xml`, `activity_main.xml`
- `values/strings.xml`, `themes.xml`, `styles.xml`, `values-night/themes.xml`, `values-v27/*`,
  `drawable/*`, `AndroidManifest.xml`
- тесты моделей/фейков/guard-тестов.

Работы:
1. Кнопка «Понял» на экране мониторинга + команда ack через host/model/service; тесты модели и
   fake host; обновление layout/строк.
2. Диалог подтверждения остановки.
3. Accessibility: assertive alarm, live regions pairing/update/diagnostics, hint поля вставки QR,
   скрим подсказки камеры, contentDescription/семантика по необходимости.
4. Понятные тексты: диагностика показывает человекочитаемую ошибку; русские подписи вместо
   технических англицизмов.
5. Pairing: подсказки по состояниям и индикатор шагов.
6. Ночной режим: KeepScreenOn-опция с сохранением в настройках.
7. Батарея: статус `IsIgnoringBatteryOptimizations` и перепроверка OnResume.
8. WindowInsets для API 35–36 и `windowLightNavigationBar` для светлой/тёмной темы.
9. Прогресс обновления: числовой процент и announce.
10. `roundIcon` в manifest.

## Шаг 3. Документы и фиксация

- `CHANGELOG.md` — Added/Changed/Fixed [Unreleased] с семейными изменениями и Verification.
- `DECISIONS.md` — границы этапа, принятые решения (ack на экране, KeepScreenOn/ночной режим,
  battery status, edge-to-edge, отложенные вопросы Store/ReconnectPolicy/peer/локализации).
- `README.md`, `docs/product/roadmap.md`, `docs/product/vision.md` — фактическое состояние
  «Семейный продукт»; Store-раздел оставить owner-gated.
- `docs/operations/device-test-checklist-v0.3.0.md` — device-пункты новых функций (не PASS).
- `D:\Harness\Work-1\store-readiness-audit-2026-12-16.md` — статусы находок: реализовано в
  «Семейном продукте» / перенесено в Store / отложено решением.

## Шаг 4. Проверки и ревью

- `dotnet build BabyMonitor.slnx -c Release --no-restore -p:NuGetAudit=false` — 0/0.
- `dotnet test BabyMonitor.slnx --no-build -c Release` — все зелёные (обновить число в docs).
- `dotnet format ... --verify-no-changes` на копии без `global.json` — exit 0.
- `dotnet list BabyMonitor.slnx package --vulnerable --include-transitive` — чисто.
- `git diff --check`; поиск control chars/битой кодировки и секретов.
- Независимое ревью субагентом против спеки и аудита; исправить замечания; коммит и push.

## Порядок и зависимости

1. Шаг 0 → Шаг 1 (тесты/код Platform+Application) → Шаг 2 (UI/App; зависит от контракта ack).
2. Шаг 3 — после стабилизации кода; Шаг 4 — финальный gate и push.
3. Каждый завершённый шаг фиксируется коммитом; финальный push в `feature/gold-standard`.
