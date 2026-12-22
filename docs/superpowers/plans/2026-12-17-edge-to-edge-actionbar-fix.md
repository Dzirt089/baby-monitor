# План: fix edge-to-edge double top inset (обрезка контента под ActionBar)

- [x] 1. Guard-тест в `tests/BabyMonitor.Architecture.Tests/ScreenRedesignTests.cs`:
  `EdgeToEdgeInsets_потребляет_insets_чтобы_ActionBar_не_получал_второй_отступ`
  — проверить, что `EdgeToEdgeInsets.cs` возвращает `WindowInsets.Consumed`.
- [x] 2. Запустить тест — Expected: FAIL (подтверждено).
- [x] 3. В `src/BabyMonitor.App/EdgeToEdgeInsets.cs` после `view.SetPadding(...)` возвращать
  `WindowInsets.Consumed` на API 30+ (на <30 — `insets`; listener там не ставится).
- [x] 4. Запустить Architecture-тесты — Expected: PASS (2/2).
- [x] 5. Build Release 0 warnings/0 errors; полный `dotnet test` — 1018/1018 зелёные.
- [x] 6. Установить APK на устройство, проверить `uiautomator dump`: ActionBar `[0,148][1224,337]`,
  content `[0,337]`, текст заголовка Home и Pairing не перекрыт; скриншоты.
