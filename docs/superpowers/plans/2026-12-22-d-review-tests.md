# План: ревью зоны D — только тесты

Дата: 2026-12-22. Спека: `docs/superpowers/specs/2026-12-22-d-review-tests-design.md`.

1. В `ForegroundNotificationAuditTests.cs`:
   - усилить contentIntent-тест: один intent связан с action, `SetPackage(PackageName)`,
     `PutExtra(MonitoringIntentKeys.Role, role.ToString())`, `SetContentIntent(GetActivity(...))`;
   - усилить DismissParentAlarmOnStop: `_snapshot` участвует в условии early-return/guard вокруг
     `CancelAlarmNotificationOnly()`;
   - добавить падающий guard DND-bypass: выбор id канала по `IsGranted()` из двух разных id,
     тот же id в `BuildParentAlarmNotification`;
   - добавить падающий guard ActionStop: ветка вызывает `StopSession(explicitStop: true)` с
     обработкой флага или напрямую `CancelAlarmNotificationOnly()`.
2. В `PairingUiAuditTests.cs`:
   - QR: `indices.Count > 0` вместо `return`;
   - UI-catch: разбор всех catch-блоков (типы `OperationCanceledException`,
     `PackageManager.NameNotFoundException`, фильтры) и лог в границах блока;
   - Parent-карточка: `showParentResponse` в обеих ветках для `_parentSection`, `_responseNote`,
     `_responseQrImage` и payload QR;
   - падающий guard ConfigChanges без `UiMode`;
   - падающий guard static lock в `AndroidTrustedDeviceStore`.
3. В `ThemeResourcesTests.cs`:
   - проверки `windowLightNavigationBar` через XML `item`, а не `Contains` по тексту;
   - helpers `LoadStyle`, `FindById`, `LoadStrings` обрабатывают дубликаты через явную
     проверку/ошибку теста без `SingleOrDefault`/`ToDictionary`-исключений.
4. Проверка: `git diff --check`, просмотр diff; зафиксировать ожидаемые падения 4 guard-тестов.
   `dotnet build/test` не запускать.
