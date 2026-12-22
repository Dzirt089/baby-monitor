# Аудит v0.7.3 — неподтверждённые и требующие решения пункты

Дата: 2026-12-22. Эти пункты **не исправлялись** в цикле 2026-12-22: их нельзя доказать
без устройства/Play/GitHub-настроек либо они требуют решения владельца.

## Требуют устройства / внешнего окружения

1. **`IsVisible` после permission-диалога** —
   `src/BabyMonitor.Platform.Android/ForegroundServices/AndroidForegroundSessionHost.cs:166-172`,
   `src/BabyMonitor.App/Presentation/PermissionActivity.cs:45-90`. На части OEM
   `onRequestPermissionsResult` может прийти раньше `onResume`, и запуск может быть отклонён
   как фоновый. Нужен прогон на реальных Android 7–16/OEM.
2. **IME insets на API 30+** — `EdgeToEdgeInsets.cs:45,113-125`, `activity_pairing.xml`.
   При `AdjustNothing` и `WindowInsets.Consumed` поле в `ScrollView` может оказаться под
   клавиатурой на части устройств. Нужен device-прогон.
3. **Будущий `uses-feature android.hardware.microphone required=false` и фильтрация Play** —
   такого `uses-feature` в `src/BabyMonitor.App/AndroidManifest.xml` сейчас нет: в разделе
   `<uses-feature>` (строка 37) объявлен только `android.hardware.camera.any required=false`,
   а `RECORD_AUDIO` объявлен как `uses-permission`. Влияние на видимость в Play Console
   проверяется только после добавления в консоли/на устройстве.
4. **Background activity start из `UpdateInstallResultReceiver`** — `LaunchUserConfirmation`
   (`UpdateInstallResultReceiver.cs:74-95`, `StartActivity` на `:87`) на Android 10+; зависит от
   видимости приложения в момент результата. Нужен device-прогон.
5. **Оптимизация Android-слоя без instrumentation-тестов** — для `Platform.Android`/`App`
   нет test-runner; изменения в них проверяются architecture-guard-тестами, сборкой и
   последующим device-прогоном владельца.
6. **Device-результаты и GitHub Environment protection** — записи TASK/README о прогонах и
   защите `release` environment из репозитория не проверяются.
7. **`dotnet format --verify-no-changes --no-restore`** — локально недоступен SDK `10.0.400`,
   указанный в `global.json` (установлен `11.0.101`); запускается на машине/CI с нужным SDK.

## Требуют внешних данных

1. **Положительный тест ONNX-классификатора плача (`cry >= 0.55`)** — ему нужна эталонная
   фикстура `tests/BabyMonitor.Infrastructure.Tests/Audio/Fixtures/cry_reference_16k_mono.f32`:
   реальная запись детского плача, 16 кГц mono float32, не меньше 15 600 сэмплов (0.975 с),
   на которой вшитая модель `cry_yamnet_int8.onnx` даёт вероятность класса
   `Baby cry, infant cry` не ниже 0.55. В репозитории размеченного набора детских плачей нет
   (внешние образцы `mahmudulhasan01/baby_crying_sound` в продукт не входят, см.
   `docs/product/cry-model-card.md`), синтетикой такой вход не воспроизвести. В HEAD
   положительного теста не было; в цикле 2026-12-22 положительный тест
   `Эталонный_cry_вход_даёт_высокую_вероятность_класса_плача` не оставлен из-за отсутствия
   внешней фикстуры (без ложного PASS). Для возврата теста нужно внешнее размеченное аудио или
   явное решение владельца о фикстуре.

## Требуют решения владельца

1. **`RECORD_AUDIO` в общем манифесте против конституции** — `.specify/memory/constitution.md`
   (раздел II) говорит, что Parent `RECORD_AUDIO` «не публикуется», а один APK для обеих ролей
   вынужденно объявляет permission и запрашивает его только для Child. Варианты: flavor/разделение
   манифестов по ролям или явное изменение формулировки конституции решением владельца.
2. **`uses-feature android.hardware.microphone required=false`** — добавить после решения по
   предыдущему пункту (чтобы не менять поведение видимости в Play до решения).
