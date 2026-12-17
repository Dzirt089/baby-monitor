# 2026-12-16 — локальный снимок подтверждения тревоги Parent в MonitoringScreenModel

**Статус:** в работе.
**Источник:** замечание ревью `src/BabyMonitor.Application/Monitoring/MonitoringScreenModel.cs:160` (low).
**Правила:** `MOBILE.md`, `AGENTS_baby_monitor.md`. Входит в объём
`docs/superpowers/specs/2026-12-16-review-fixes-design.md` §3.5.6 (UI ack).

## 1. Дефект

После успешного `AcknowledgeParentAlarmAsync` модель делает только `ClearError(); RaiseChanged();`.
`Snapshot.ParentAlarmAcknowledged` не меняется и остаётся `false`, пока не придёт новый snapshot
от сервиса. Из-за этого в `MonitoringActivity.Render` условие
`showUnacknowledgedAlarm` (`media.ParentAlarmActive && ParentAlarmAcknowledged != true`) остаётся
истинным, и кнопка «Понял» кратковременно (или дольше) остаётся видимой после подтверждения.

## 2. Требование

1. В ветке успеха `AcknowledgeParentAlarmAsync` применить локальный снимок с
   `ParentAlarmAcknowledged = true`, не дожидаясь нового snapshot от сервиса.
2. Не переписывать более новый снимок, пришедший от сервиса во время `await`, устаревшим
   состоянием (гонка). Обновлять только поле `ParentAlarmAcknowledged` у актуального снимка, и
   только если снимок всё ещё относится к той же подтверждаемой тревоге (то же активное
   `ParentAlarmActive`, роль Parent, не терминальный). Если снимок сменился/стал терминальным —
   локально не перезаписывать.
3. Существующие тесты не ломать; стиль сохранить.

## 3. Подход

ViewModel Presentation-agnostic, `_host.Current` доступен (см. `IForegroundSessionHost.Current`).
Не вызываем `GetSnapshotAsync` повторно (лишний I/O, и `Current` уже содержит актуальный снимок).

Реализация в ветке успеха:
```
ClearError();
if (Snapshot is { Role: Parent, Media: { ParentAlarmActive: true }, ParentAlarmAcknowledged: false,
                 IsTerminal: false })
{
    Apply(Snapshot with { ParentAlarmAcknowledged = true });
}
else
{
    RaiseChanged();
}
```
`Apply` сам вызывает `RaiseChanged`, поэтому отдельный вызов не нужен. Гонка: если во время
`await` пришёл более новый snapshot, `Snapshot` заменился — проверка откажет либо применится к
уже актуальному снимку (если условие по-прежнему выполняется на новой версии, поле ещё false —
обновим только нужное поле, термально не трогаем). Повторный ack после подтверждения отсекается
первым guard (`ParentAlarmAcknowledged: false`).

## 4. Тесты

В `tests/.../MonitoringScreenModelTests.cs`:
1. После успешного ack `Snapshot.ParentAlarmAcknowledged == true` без дополнительного snapshot от
   host, и событие `Changed` уведомляет.
2. При неуспешном ack снимок не меняется (остаётся `ParentAlarmAcknowledged == false`).
3. Гонка: пока ack ждёт, host публикует новый snapshot (например, тот же активный снимок либо
   терминальный Stopped) — успешный ack не перетирает его устаревшим состоянием.