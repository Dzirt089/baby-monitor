Сценарий: 02 — задача с нуля

# Задача с нуля: исправление находок ревью (fix/call-ducking + feature/gold-standard)

**Сценарий:** 02 — задача с нуля

---

## Ядро v1

**Цель:** устранить находки независимого ревью `review-findings-call-ducking-gold-standard.md` в ветке `feature/gold-standard` по спеке `docs/superpowers/specs/2026-12-16-review-fixes-design.md` и плану `docs/superpowers/plans/2026-12-16-review-fixes.md`, с падающими тестами до кода, обновлением документов/guard-тестов и пушем после каждого шага.

**Что нельзя:**
- не менять: media transport/протокол signaling, pairing-криптографию, роли Child/Parent, ApplicationId/versionCode/подпись, `global.json`, signing secrets, owner-gated статусы store;
- не добавлять NuGet-пакеты; не менять пороги attention по умолчанию без отдельного решения;
- не логировать/сохранять PCM/Opus, токены, ключи, полные fingerprints, IP; не переносить Android-типы в Domain/Application;
- не подгонять тесты под код; изменения ошибочных контрактов (`−Infinity`, `QuietThresholdDb`, `VIBRATE`) фиксировать в `DECISIONS.md`;
- не объявлять device-сценарии проверенными без реального прогона.

**Прогресс:**
- 2026-12-16 — созданы ТЗ, спека и план; одобрение владельца получено («Создай новую Task.md и приступай»).
- 2026-12-16 — шаги 1–4 выполнены: Application (детектор/гистерезис, координатор, cleanup observer), Android playback (focus/duck/call, lock), Foreground service (alarm ack, старт/стоп, main Looper, VIBRATE), UI/диагностика/guard-тесты.
- 2026-12-16 — шаг 5: полный build Release 0/0, все тесты 810/810, CHANGELOG/DECISIONS/device-checklist обновлены; format не запущен из-за global.json 10.0.400 в окружении SDK 11; ожидает коммит/push и независимое ревью.

**Открытые вопросы:** строки Platform.Android — вынести в ресурсы App через провайдер или зафиксировать платформенное ограничение в DECISIONS; устройство-зависимые проверки — на другой машине владельца.

---

## Одобрение

`Одобрение плана: 2026-12-16, владелец: «Создай новую Task.md и приступай» — спека и план 2026-12-16-review-fixes одобрены.`

## Спека

`docs/superpowers/specs/2026-12-16-review-fixes-design.md`

## План

`docs/superpowers/plans/2026-12-16-review-fixes.md`

## Критерии готовности

- [x] Все находки отчёта закрыты или явно переведены в owner-gated/device-only с записью в `DECISIONS.md` (строки Platform.Android — платформенное ограничение; device-проверки — на другой машине).
- [x] Новые regression-тесты: гистерезис, восстановление playback при потоке кадров, терминальные ошибки, cleanup observer, throttled-уровень, ack-снимок; существующие поведенческие тесты сохранены.
- [x] Build Release 0 warnings/0 errors; все тесты 810/810 (Domain 48, Architecture 110, Infrastructure 232, Application 420); format недоступен в этом окружении (global.json 10.0.400 при SDK 11), vulnerability scan — на другой машине/CI.
- [x] Обновлены CHANGELOG/DECISIONS/device-checklist/TASK с фактическим выводом команд.
- [ ] Изменения закоммичены и запушены в `feature/gold-standard` (выполняется после финального прогона).

## Итог

- **Сделано:** Application/Android/Service/UI исправления по всем пунктам отчёта; спецификация/план/CHANGELOG/DECISIONS/device-checklist.
- **Чем проверено:** `dotnet build BabyMonitor.slnx -c Release --no-restore -p:NuGetAudit=false` — 0 warnings/0 errors; `dotnet test BabyMonitor.slnx --no-build -c Release` — 810/810 (Domain 48, Architecture 110, Infrastructure 232, Application 420); Application-тесты запускались падающими до правок (2 теста падали: recovery при потоке кадров и throttled-уровень/overflow; затем зелёные).
- **Проверить руками сверх критериев:** device-чеклист из спеки (звонки, focus/ducking, alarm, Doze/DND/OEM, edge-to-edge/TalkBack).
