# План: ревью цикла 2 (зона B) — production/docs-исправления

Дата: 2026-12-22. Спека: `docs/superpowers/specs/2026-12-22-updates-review-cycle2-production-design.md`.

1. `AndroidUpdateInstallStatusStore.cs`:
   - `Save(UpdateInstallStatus, out UpdateInstallStatusSnapshot)` возвращает фактически
     записанный снимок (status + unix-ms `RecordedAt`), сохраняет общий lock;
   - совместимый `Save(UpdateInstallStatus)` делегирует в overload;
   - `Clear(UpdateInstallStatus expectedStatus, DateTimeOffset expectedRecordedAt)` под
     `PreferencesLock` валидирует persisted статус и timestamp (try/catch
     `ArgumentOutOfRangeException`), затем удаляет только совпавший снимок.
2. `UpdateInstallStatus.cs`: `UpdateInstallStatusChangedEventArgs` получает `RecordedAt`
   и совместимый конструктор; `UpdateInstallStatusNotifier` принимает timestamp и передаёт
   его в аргументы; `UpdateInstallResultReceiver.Publish` берёт timestamp из `Save`.
3. `UpdateInstallStatusSource.cs`: после принятой доставки вызывает
   `_store.Clear(args.Status, args.RecordedAt)`.
4. `docs/operations/audit-2026-12-22-unproven-and-decisions.md`: полные пути к
   `AndroidForegroundSessionHost.cs`/`PermissionActivity.cs`, корректное описание
   `uses-feature microphone` в манифесте.
5. Проверить diff, окончания строк и guard-условия статически; `dotnet build/test` не
   запускать.
