# План: локальный снимок подтверждения тревоги Parent

**Спека:** `docs/superpowers/specs/2026-12-16-ack-local-snapshot-design.md`
**Входит в:** `docs/superpowers/plans/2026-12-16-review-fixes.md`.
**Одобрение:** активный `TASK.md` одобрен владельцем; задача — точечный фикс замечания ревью,
main agent запускает build/test/format позже, отдельного Одобрения не требуется (по указанию задачи).

## Шаг 1. Тест (падающий)

В `tests/BabyMonitor.Application.Tests/Monitoring/MonitoringScreenModelTests.cs`:

1. `Acknowledge_успех_локально_подтверждает_тревогу_и_событие_Changed_уведомляет` — после
   успешного ack без нового snapshot host `Snapshot.ParentAlarmAcknowledged == true`, `Changed`
   увеличивает счётчик, `IsBusy == false`, `ErrorCode == null`.
2. `Acknowledge_ошибка_не_меняет_снимок` — при неуспешном ack `Snapshot` остаётся равен
   исходному (`ParentAlarmAcknowledged == false`), код ошибки установлен.
3. `Acknowledge_успех_не_перетирает_более_новый_терминальный_снимок` — гонка: пока ack ждёт,
   host публикует терминальный снимок (`Stopped`); несмотря на успех ack `Snapshot` остаётся
   терминальным (не перезаписан acknowledged-состоянием).

## Шаг 2. Код

В `src/BabyMonitor.Application/Monitoring/MonitoringScreenModel.cs`, ветка успеха ack — применить
локальный `Snapshot with { ParentAlarmAcknowledged = true }` с guard против перезаписи более
нового/терминального снимка; `Apply` уже поднимает `Changed`.

## Шаг 3. Проверка

- main agent прогоняет build/test (SDK 11, workdir `C:\Users\teho19\AppData\Local\Temp\gigatool\sdk11`).
- Здесь: `git diff --check` по своим файлам.